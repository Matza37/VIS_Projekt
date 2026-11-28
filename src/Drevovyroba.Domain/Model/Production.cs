using Drevovyroba.Domain.Common;

namespace Drevovyroba.Domain.Model;

public class Machine : BaseEntity
{
    public string Name { get; internal set; } = "";
    public ProductType ProductionType { get; internal set; }
    public decimal CapacityKgPerHour { get; internal set; }
    public MachineStatus Status { get; internal set; }

    internal Machine() { }

    public Machine(string name, ProductType productionType, decimal capacityKgPerHour)
    {
        Name = name;
        ProductionType = productionType;
        CapacityKgPerHour = capacityKgPerHour;
        Status = MachineStatus.Volny;
    }

    public string Code => $"#{Id:00}";
    public bool IsWorking => Status != MachineStatus.Porucha;

    public void Occupy()
    {
        if (Status != MachineStatus.Volny) throw new DomainException($"Stroj {Code} {Name} není volný (stav: {Status.Text()}).");
        Status = MachineStatus.VProvozu;
        MarkUpdated();
    }

    public void Release()
    {
        if (Status == MachineStatus.VProvozu) Status = MachineStatus.Volny;
        MarkUpdated();
    }

    public void ReportBreakdown()
    {
        Status = MachineStatus.Porucha;
        MarkUpdated();
    }

    public void Repair()
    {
        if (Status != MachineStatus.Porucha) throw new DomainException($"Stroj {Code} {Name} není v poruše.");
        Status = MachineStatus.Volny;
        MarkUpdated();
    }
}

/// <summary>Výsledek dokončení výroby (UC-14).</summary>
public sealed record FinishResult(decimal ActualKg, decimal LossKg)
{
    public bool HasLoss => LossKg > 0;
}

/// <summary>Úkol výroby ve frontě (případně navázaný na objednávku).</summary>
public class ProductionTask : BaseEntity
{
    public string Number { get; internal set; } = "";
    public Product Product { get; internal set; } = null!;
    public Order? Order { get; internal set; }
    public decimal PlannedKg { get; internal set; }
    public decimal? ActualKg { get; internal set; }
    public Priority Priority { get; internal set; }
    public ProductionStatus Status { get; internal set; }
    public Machine? Machine { get; internal set; }
    public Employee? Operator { get; internal set; }
    public DateTime? StartedAt { get; internal set; }
    public DateTime? EstimatedEnd { get; internal set; }
    public DateTime? FinishedAt { get; internal set; }

    internal ProductionTask() { }

    public ProductionTask(string number, Product product, Order? order, decimal plannedKg, Priority priority)
    {
        if (plannedKg <= 0) throw new DomainException("Plánované množství výroby musí být kladné.");
        Number = number;
        Product = product;
        Order = order;
        PlannedKg = decimal.Round(plannedKg, 1);
        Priority = priority;
        Status = ProductionStatus.VeFronte;
    }

    public bool IsOpen => Status is ProductionStatus.VeFronte or ProductionStatus.Probiha or ProductionStatus.Pozastaveno;

    /// <summary>UC-13: zahájení výroby na stroji (suroviny rezervuje služba podle receptury).</summary>
    public void Start(Machine machine, Employee operatorEmployee, DateTime now)
    {
        Ensure(ProductionStatus.Probiha, ProductionStatus.VeFronte);
        if (machine.ProductionType != Product.Type)
            throw new DomainException($"Stroj {machine.Name} nevyrábí {Product.Type.Text().ToLower()}.");
        machine.Occupy();
        Machine = machine;
        Operator = operatorEmployee;
        StartedAt = now;
        EstimatedEnd = now.AddHours((double)(PlannedKg / machine.CapacityKgPerHour));
        Status = ProductionStatus.Probiha;
        MarkUpdated();
    }

    /// <summary>UC-14 krok 3 / alt. 3.2: dokončení se skutečným množstvím.</summary>
    public FinishResult Finish(decimal actualKg, DateTime now)
    {
        Ensure(ProductionStatus.Dokonceno, ProductionStatus.Probiha);
        if (actualKg <= 0) throw new DomainException("Vyrobené množství musí být kladné.");
        if (actualKg > PlannedKg)
            throw new DomainException($"Vyrobené množství nesmí být vyšší než plán ({Kg.Format(PlannedKg)}).");
        ActualKg = decimal.Round(actualKg, 1);
        FinishedAt = now;
        Status = ProductionStatus.Dokonceno;
        Machine?.Release();
        MarkUpdated();
        return new FinishResult(ActualKg.Value, PlannedKg - ActualKg.Value);
    }

    public void Pause()
    {
        Ensure(ProductionStatus.Pozastaveno, ProductionStatus.Probiha);
        Status = ProductionStatus.Pozastaveno;
        MarkUpdated();
    }

    public void Resume(DateTime now, int pausedMinutes)
    {
        Ensure(ProductionStatus.Probiha, ProductionStatus.Pozastaveno);
        Status = ProductionStatus.Probiha;
        EstimatedEnd = (EstimatedEnd ?? now).AddMinutes(pausedMinutes);
        MarkUpdated();
    }

    /// <summary>UC-15 alt.: drobný zásek posune odhadovaný konec výroby.</summary>
    public void Delay(int minutes)
    {
        if (Status != ProductionStatus.Probiha) throw new DomainException("Zdržení lze zadat jen u probíhající výroby.");
        EstimatedEnd = (EstimatedEnd ?? DomainTime.Now).AddMinutes(minutes);
        MarkUpdated();
    }

    public void Cancel()
    {
        Ensure(ProductionStatus.Zruseno, ProductionStatus.VeFronte, ProductionStatus.Pozastaveno);
        Status = ProductionStatus.Zruseno;
        MarkUpdated();
    }

    public void SetPriority(Priority priority)
    {
        if (!IsOpen) throw new DomainException("Prioritu lze změnit jen u otevřeného úkolu.");
        Priority = priority;
        MarkUpdated();
    }

    /// <summary>UC-14 alt. 3.5: nový úkol na chybějící množství s vysokou prioritou.</summary>
    public ProductionTask CreateRemainder(string number, decimal missingKg) =>
        new(number, Product, Order, missingKg, Priority.Vysoka);

    private void Ensure(ProductionStatus target, params ProductionStatus[] from)
    {
        if (!from.Contains(Status))
            throw new DomainException($"Úkol {Number} nelze převést ze stavu „{Status.Text()}“ do „{target.Text()}“.");
    }
}

/// <summary>Záznam poruchy nebo zdržení stroje (UC-15).</summary>
public class FaultLog : BaseEntity
{
    public const int MaxJamMinutes = 480;

    public Machine Machine { get; internal set; } = null!;
    public ProductionTask? ProductionTask { get; internal set; }
    public FaultType FaultType { get; internal set; }
    public int? DelayMinutes { get; internal set; }
    public string? Description { get; internal set; }
    public Employee? ReportedBy { get; internal set; }

    internal FaultLog() { }

    public FaultLog(Machine machine, ProductionTask? task, FaultType type, int? delayMinutes, string? description, Employee? reportedBy)
    {
        if (type != FaultType.FatalniPorucha && delayMinutes is not (>= 1 and <= MaxJamMinutes))
            throw new DomainException($"Zdržení musí být 1–{MaxJamMinutes} minut.");
        if (type == FaultType.FatalniPorucha && string.IsNullOrWhiteSpace(description))
            throw new DomainException("U fatální poruchy je popis povinný.");
        if (description is { Length: > 500 }) throw new DomainException("Popis může mít max. 500 znaků.");
        Machine = machine;
        ProductionTask = task;
        FaultType = type;
        DelayMinutes = type == FaultType.FatalniPorucha ? null : delayMinutes;
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        ReportedBy = reportedBy;
    }
}
