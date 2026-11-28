using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Domain.Events;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;
using Drevovyroba.Domain.Security;

namespace Drevovyroba.Domain.Services;

/// <summary>Fasáda UC-11, UC-12–15 a UC-23 (výroba a stroje).</summary>
public sealed class ProductionService(ServiceContext context) : ApplicationService(context)
{
    public IReadOnlyList<MachineDto> GetMachines(CurrentUser user) => Run(nameof(GetMachines), uow =>
    {
        AuthorizationService.Require(user, Role.Operator);
        return uow.Machines.GetAll().OrderBy(m => m.Id).Select(m => m.ToDto()).ToList();
    });

    /// <summary>UC-12: fronta úkolů pro typ zvoleného stroje (vysoká priorita první).</summary>
    public IReadOnlyList<ProductionTaskDto> GetQueue(CurrentUser user, int? machineId) => Run(nameof(GetQueue), uow =>
    {
        AuthorizationService.Require(user, Role.Operator);
        var machine = machineId is null ? null : GetMachine(uow, machineId.Value);
        return uow.ProductionTasks.GetOpen()
            .Where(t => machine is null || t.Product.Type == machine.ProductionType)
            .OrderBy(t => t.Status == ProductionStatus.VeFronte ? 1 : 0)
            .ThenByDescending(t => t.Priority).ThenBy(t => t.CreatedAt).ThenBy(t => t.Id)
            .Select(t => t.ToDto()).ToList();
    });

    public ProductionTaskDto? GetActiveTask(CurrentUser user, int machineId) => Run(nameof(GetActiveTask), uow =>
    {
        AuthorizationService.Require(user, Role.Operator);
        return uow.ProductionTasks.GetActiveOnMachine(machineId)?.ToDto();
    });

    /// <summary>UC-13: zahájení výroby – přiřazení stroje a operátora, rezervace surovin podle receptury.</summary>
    public OperationResult StartTask(CurrentUser user, int machineId, int taskId) => Run(nameof(StartTask), uow =>
    {
        AuthorizationService.Require(user, Role.Operator);
        var machine = GetMachine(uow, machineId);
        if (uow.ProductionTasks.GetActiveOnMachine(machineId) is { } running)
            throw new DomainException($"Na stroji {machine.Code} už běží úkol {running.Number}.");
        var task = uow.ProductionTasks.GetById(taskId) ?? throw new NotFoundException("Úkol výroby nenalezen.");
        var op = uow.Employees.GetById(user.Id ?? 0) ?? throw new DomainException("Operátor nenalezen.");

        foreach (var (material, kg) in task.Product.RequiredRawMaterials(task.PlannedKg))
            material.Reserve(kg); // při nedostatku DomainException → zahájení se odmítne
        task.Start(machine, op, Clock.Now);
        if (task.Order is { Status: OrderStatus.CekaNaMaterial } order)
        {
            order.MarkInProduction();
            uow.AddEvent(new OrderStatusChangedEvent(user.Id, order, OrderStatus.CekaNaMaterial));
        }
        uow.AddEvent(new ProductionStartedEvent(user.Id, task));
        return Result($"Výroba {task.Number} zahájena na stroji {machine.Code} {machine.Name}, odhad konce {task.EstimatedEnd:HH:mm}.", Complete(uow));
    });

    /// <summary>UC-14: ukončení výroby a naskladnění (alt. 3.1–3.5: vyrobeno méně → nový úkol s vysokou prioritou).</summary>
    public OperationResult FinishTask(CurrentUser user, int machineId, decimal actualKg) => Run(nameof(FinishTask), uow =>
    {
        AuthorizationService.Require(user, Role.Operator);
        var task = uow.ProductionTasks.GetActiveOnMachine(machineId);
        if (task is not { Status: ProductionStatus.Probiha }) throw new DomainException("Na stroji neběží žádná výroba.");

        var reservedRaw = task.Product.RequiredRawMaterials(task.PlannedKg);
        var result = task.Finish(actualKg, Clock.Now);                     // krok 3
        task.Product.AddStock(result.ActualKg);                             // krok 4
        foreach (var (material, kg) in reservedRaw) material.ConsumeReserved(kg); // celá rezervace (ztráta = rozdíl)

        var warnings = new List<string>();
        ProductionTask? remainder = null;
        var order = task.Order;
        if (order is { IsClosed: false })
        {
            task.Product.Reserve(result.ActualKg);                          // krok 5
            if (result.HasLoss)                                             // alt. 3.4–3.5
            {
                remainder = task.CreateRemainder(DocumentNumberGenerator.Instance.NextTaskNumber(uow, Clock.Now.Year), result.LossKg);
                uow.ProductionTasks.Add(remainder);
                warnings.Add($"Vyrobeno o {Kg.Format(result.LossKg)} méně – vytvořen úkol {remainder.Number} s vysokou prioritou. Objednávka {order.Number} zůstává „Ve výrobě“.");
            }
            var open = uow.ProductionTasks.GetByOrder(order.Id).Count(t => t.IsOpen) + (remainder is null ? 0 : 1);
            if (order.TryMarkReadyForDelivery(open))
                uow.AddEvent(new OrderStatusChangedEvent(user.Id, order, OrderStatus.VeVyrobe));
        }
        else if (result.HasLoss)
            warnings.Add($"Vyrobeno o {Kg.Format(result.LossKg)} méně (ztráta zapsána do auditu).");

        uow.AddEvent(new ProductionFinishedEvent(user.Id, task, result, remainder));
        var msg = $"Výroba {task.Number} dokončena: naskladněno {Kg.Format(result.ActualKg)} {task.Product.Name}."
                  + (order is null ? "" : $" Objednávka {order.Number}: {order.Status.Text()}.");
        return Result(msg, Complete(uow), warnings);
    });

    /// <summary>UC-15: nahlášení poruchy (hlavní průběh) nebo zdržení (alt. 3.1–3.5).</summary>
    public OperationResult ReportFault(CurrentUser user, int machineId, FaultType type, int? minutes, string? description) => Run(nameof(ReportFault), uow =>
    {
        AuthorizationService.Require(user, Role.Operator);
        var task = uow.ProductionTasks.GetActiveOnMachine(machineId);
        if (task is not { Status: ProductionStatus.Probiha, Machine: not null }) throw new DomainException("Na stroji neběží žádná výroba.");
        var machine = task.Machine;
        var reporter = uow.Employees.GetById(user.Id ?? 0);
        var log = new FaultLog(machine, task, type, minutes, description, reporter);
        uow.FaultLogs.Add(log);

        if (type == FaultType.FatalniPorucha)
        {
            machine.ReportBreakdown();                                      // krok 4
            task.Pause();
            var affected = AffectedOrders(uow, machine, task);
            foreach (var o in affected) o.MarkAtRisk();                     // krok 5
            uow.AddEvent(new MachineBreakdownEvent(user.Id, machine, task, affected, log.Description!)); // krok 6 (Observer)
            return Result($"Stroj {machine.Code} {machine.Name} je v poruše, výroba {task.Number} pozastavena. Vlastník byl upozorněn.",
                Complete(uow), affected.Select(o => $"Ohrožená objednávka {o.Number} – termín se upřesňuje."));
        }

        task.Delay(log.DelayMinutes!.Value);                                // alt. 3.4–3.5
        uow.AddEvent(new MachineDelayEvent(user.Id, machine, task, type, log.DelayMinutes.Value));
        return Result($"Zdržení {log.DelayMinutes} min zapsáno. Nový odhad konce výroby {task.Number}: {task.EstimatedEnd:HH:mm}.", Complete(uow));
    });

    /// <summary>UC-23: obnovení provozu stroje – pozastavená výroba pokračuje, objednávky ztratí příznak ohrožení.</summary>
    public OperationResult RepairMachine(CurrentUser user, int machineId) => Run(nameof(RepairMachine), uow =>
    {
        AuthorizationService.Require(user, Role.Operator);
        var machine = GetMachine(uow, machineId);
        var paused = uow.ProductionTasks.GetActiveOnMachine(machineId);
        var lastFault = uow.FaultLogs.GetByMachine(machineId).MaxBy(f => f.CreatedAt);
        machine.Repair();
        if (paused is { Status: ProductionStatus.Pozastaveno })
        {
            machine.Occupy();
            var pausedMinutes = lastFault is null ? 0 : (int)Math.Max(0, (Clock.Now - lastFault.CreatedAt).TotalMinutes);
            paused.Resume(Clock.Now, pausedMinutes);
        }
        else paused = null;

        var warnings = new List<string>();
        var atRisk = uow.ProductionTasks.GetOpen().Where(t => t.Product.Type == machine.ProductionType && t.Order is { AtRisk: true })
            .Select(t => t.Order!).Distinct().ToList();
        foreach (var o in atRisk)
        {
            o.ClearRisk();
            warnings.Add($"Objednávka {o.Number} už není ohrožená.");
        }
        uow.AddEvent(new MachineRepairedEvent(user.Id, machine, paused));
        var commit = Complete(uow);
        return Result($"Stroj {machine.Code} {machine.Name} je opět v provozu." + (paused is null ? "" : $" Výroba {paused.Number} pokračuje."),
            commit, warnings.Append("Pro přepočet termínů spusťte UC-21 (menu vlastníka 7)."));
    });

    /// <summary>UC-11: mimořádná priorita výrobě.</summary>
    public OperationResult SetPriority(CurrentUser user, int taskId, Priority priority) => Run(nameof(SetPriority), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        var t = uow.ProductionTasks.GetById(taskId) ?? throw new NotFoundException("Úkol výroby nenalezen.");
        t.SetPriority(priority);
        return Result($"Úkol {t.Number} má prioritu {priority.Text()}.", Complete(uow));
    });

    /// <summary>Objednávky navázané na úkol a na frontu daného typu (pokud žádný jiný stroj typu nejede).</summary>
    private static List<Order> AffectedOrders(IUnitOfWork uow, Machine machine, ProductionTask task)
    {
        var type = machine.ProductionType;
        var orders = new List<Order>();
        if (task.Order is { IsClosed: false } o) orders.Add(o);
        var otherWorking = uow.Machines.GetAll().Any(m => m.ProductionType == type && m.IsWorking && m != machine);
        if (!otherWorking)
            foreach (var t in uow.ProductionTasks.GetOpen().Where(t => t.Product.Type == type && t.Order is { IsClosed: false }))
                if (!orders.Contains(t.Order!)) orders.Add(t.Order!);
        return orders;
    }

    private static Machine GetMachine(IUnitOfWork uow, int id) => uow.Machines.GetById(id) ?? throw new NotFoundException("Stroj nenalezen.");
}
