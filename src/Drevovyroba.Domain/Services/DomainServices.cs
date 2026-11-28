using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;
using Drevovyroba.Domain.Scheduling;

namespace Drevovyroba.Domain.Services;

/// <summary>Sestaví vstup pro výpočet termínu ze stavu strojů a fronty výroby.</summary>
public static class EstimateContextBuilder
{
    public static EstimateContext Build(IUnitOfWork uow, DateOnly today,
        IReadOnlyDictionary<ProductType, decimal> productionKg,
        IEnumerable<ProductionTask> queueTasks,
        IEnumerable<RawMaterial> missingMaterials)
    {
        var machines = uow.Machines.GetAll();
        var capacity = machines.GroupBy(m => m.ProductionType).ToDictionary(g => g.Key, g => g.Sum(m => m.CapacityKgPerHour));
        var broken = machines.GroupBy(m => m.ProductionType).Where(g => g.All(m => !m.IsWorking)).Select(g => g.Key).ToHashSet();
        var queue = queueTasks.Where(t => t.IsOpen).GroupBy(t => t.Product.Type).ToDictionary(g => g.Key, g => g.Sum(t => t.PlannedKg));
        var lead = missingMaterials.Select(m => m.DefaultSupplier?.LeadTimeDays ?? 0).DefaultIfEmpty(0).Max();
        return new EstimateContext
        {
            Today = today,
            ProductionKg = productionKg,
            QueueKg = queue,
            Capacity = capacity,
            BrokenTypes = broken,
            MaxSupplierLeadDays = lead
        };
    }
}

/// <summary>Vytváří / doplňuje návrhy požadavků na suroviny u výchozího dodavatele.</summary>
public static class SupplyPlanner
{
    public static IReadOnlyList<SupplyRequest> Propose(IUnitOfWork uow, IEnumerable<(RawMaterial Material, decimal Kg)> needs)
    {
        var touched = new List<SupplyRequest>();
        var drafts = uow.SupplyRequests.GetByStatus(SupplyRequestStatus.Navrh).ToList();
        foreach (var (material, kg) in needs.Where(n => n.Kg > 0))
        {
            var supplier = material.DefaultSupplier
                ?? throw new DomainException($"Surovina {material.Name} nemá výchozího dodavatele.");
            var request = drafts.FirstOrDefault(r => r.Supplier.Id == supplier.Id && r.Supplier == supplier);
            if (request is null)
            {
                request = new SupplyRequest(supplier);
                uow.SupplyRequests.Add(request);
                drafts.Add(request);
            }
            request.AddOrIncrease(material, kg);
            if (!touched.Contains(request)) touched.Add(request);
        }
        return touched;
    }
}

/// <summary>Factory Method – tvůrce úkolu jízdy. Potomci rozhodují, jaký úkol vznikne.</summary>
public abstract class RouteTaskCreator
{
    protected abstract RouteTask CreateTask();
    public abstract decimal WeightKg { get; }
    public abstract decimal DistanceKm { get; }

    /// <summary>Operace, která používá tovární metodu: vytvoří úkol a zařadí ho do plánu.</summary>
    public RouteTask AddTo(DailyRoute route)
    {
        var task = CreateTask();
        route.Add(task);
        return task;
    }
}

public sealed class DeliveryTaskCreator(Order order) : RouteTaskCreator
{
    protected override RouteTask CreateTask() => new DeliveryTask(order);
    public override decimal WeightKg => order.WeightKg;
    public override decimal DistanceKm => order.DistanceKm;
}

public sealed class PickupTaskCreator(SupplyRequest request) : RouteTaskCreator
{
    protected override RouteTask CreateTask() => new PickupTask(request);
    public override decimal WeightKg => request.TotalKg;
    public override decimal DistanceKm => request.Supplier.DistanceKm;
}

/// <summary>Výpočet časů zastávek (start 7:00, jízda 50 km/h, min. 10 min, zastávka 30 min).</summary>
public static class RouteScheduler
{
    public static void AssignTimes(DailyRoute route, IReadOnlyCollection<RouteTask> newTasks)
    {
        if (route.Status == RouteStatus.Planovano)
        {
            var planned = route.Tasks.Where(t => t.Status == RouteTaskStatus.Planovano).OrderBy(t => t.DistanceKm).ToList();
            Schedule(planned, route.Date.ToDateTime(WorkingHours.Delivery.Start), 0);
        }
        else
        {
            var last = route.Tasks.Where(t => t.IsPending && !newTasks.Contains(t)).MaxBy(t => t.PlannedTime);
            var start = (last?.PlannedTime ?? route.Date.ToDateTime(WorkingHours.Delivery.Start)).AddMinutes(last is null ? 0 : WorkingHours.StopMinutes);
            Schedule(newTasks.OrderBy(t => t.DistanceKm).ToList(), start, last?.DistanceKm ?? 0);
        }
        route.Recalculate();
    }

    private static void Schedule(IReadOnlyList<RouteTask> tasks, DateTime time, decimal previousKm)
    {
        foreach (var t in tasks)
        {
            var drive = Math.Max(10, WorkingHours.DriveMinutes(Math.Abs(t.DistanceKm - previousKm)));
            var arrival = time.AddMinutes(drive);
            t.SetPlannedTime(arrival);
            time = arrival.AddMinutes(WorkingHours.StopMinutes);
            previousKm = t.DistanceKm;
        }
    }
}
