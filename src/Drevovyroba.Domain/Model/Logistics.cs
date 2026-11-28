using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Scheduling;

namespace Drevovyroba.Domain.Model;

/// <summary>
/// Úkol jízdy – abstraktní předek rozvozu a vyzvednutí surovin
/// (v DB Single Table Inheritance: route_tasks.task_type = 'D' / 'P').
/// </summary>
public abstract class RouteTask : BaseEntity
{
    public int Sequence { get; internal set; }
    public DateTime? PlannedTime { get; internal set; }
    public RouteTaskStatus Status { get; internal set; } = RouteTaskStatus.Planovano;
    public decimal DistanceKm { get; internal set; }
    public DateOnly? PostponedTo { get; internal set; }
    public DailyRoute? Route { get; internal set; }

    public abstract string TypeName { get; }
    public abstract decimal WeightKg { get; }
    public abstract string Describe();

    public bool IsPending => Status is RouteTaskStatus.Planovano or RouteTaskStatus.NaCeste;

    public virtual void MarkOnTheWay() => Change(RouteTaskStatus.NaCeste, RouteTaskStatus.Planovano);
    public virtual void Complete() => Change(RouteTaskStatus.Splneno, RouteTaskStatus.NaCeste);

    public void Postpone(DateOnly to)
    {
        Change(RouteTaskStatus.Presunuto, RouteTaskStatus.Planovano, RouteTaskStatus.NaCeste);
        PostponedTo = to;
    }

    public void Cancel() => Change(RouteTaskStatus.Zruseno, RouteTaskStatus.Planovano);

    public void SetPlannedTime(DateTime time)
    {
        PlannedTime = time;
        MarkUpdated();
    }

    protected void Change(RouteTaskStatus target, params RouteTaskStatus[] from)
    {
        if (!from.Contains(Status))
            throw new DomainException($"Úkol jízdy #{Id} nelze převést ze stavu „{Status.Text()}“ do „{target.Text()}“.");
        Status = target;
        MarkUpdated();
    }
}

/// <summary>Rozvoz objednávky zákazníkovi.</summary>
public class DeliveryTask : RouteTask
{
    public Order Order { get; internal set; } = null!;

    internal DeliveryTask() { }
    public DeliveryTask(Order order) { Order = order; DistanceKm = order.DistanceKm; }

    public override string TypeName => "Rozvoz";
    public override decimal WeightKg => Order.WeightKg;
    public override string Describe() =>
        $"Rozvoz {Order.Number} – {Order.Customer.DisplayName}, {Order.DeliveryAddress} ({Kg.Format(WeightKg)})";
}

/// <summary>Naložené množství jedné suroviny u dodavatele.</summary>
public sealed class PickupTaskLine
{
    public int Id { get; internal set; }
    public RawMaterial RawMaterial { get; internal set; } = null!;
    public decimal OrderedKg { get; internal set; }
    public decimal? LoadedKg { get; internal set; }

    internal PickupTaskLine() { }
    internal PickupTaskLine(RawMaterial rawMaterial, decimal orderedKg) { RawMaterial = rawMaterial; OrderedKg = orderedKg; }

    public decimal Shortage => LoadedKg is { } l ? Math.Max(0, OrderedKg - l) : 0;
}

/// <summary>Vyzvednutí surovin u dodavatele.</summary>
public class PickupTask : RouteTask
{
    public SupplyRequest SupplyRequest { get; internal set; } = null!;
    internal List<PickupTaskLine> LineList { get; } = [];
    public IReadOnlyList<PickupTaskLine> Lines => LineList;

    internal PickupTask() { }

    public PickupTask(SupplyRequest request)
    {
        SupplyRequest = request;
        DistanceKm = request.Supplier.DistanceKm;
        foreach (var item in request.Items) LineList.Add(new PickupTaskLine(item.RawMaterial, item.QuantityKg));
    }

    public override string TypeName => "Vyzvednutí";
    public override decimal WeightKg => LineList.Sum(l => l.LoadedKg ?? l.OrderedKg);
    public override string Describe() =>
        $"Naložit suroviny – {SupplyRequest.Supplier.Name} ({string.Join(", ", LineList.Select(l => $"{l.RawMaterial.Name} {Kg.Format(l.OrderedKg)}"))})";

    /// <summary>UC-17 krok 4 / alt. 3.2–3.3: potvrzení skutečně naloženého množství (klíč = Id suroviny).</summary>
    public void ConfirmLoaded(IReadOnlyDictionary<int, decimal> loadedByMaterialId)
    {
        if (Status != RouteTaskStatus.Planovano) throw new DomainException("Naložení lze potvrdit jen u plánovaného úkolu.");
        foreach (var line in LineList)
        {
            var loaded = loadedByMaterialId.TryGetValue(line.RawMaterial.Id, out var kg) ? kg : line.OrderedKg;
            if (loaded < 0) throw new DomainException("Naložené množství nesmí být záporné.");
            if (loaded > line.OrderedKg)
                throw new DomainException($"Naložené množství {line.RawMaterial.Name} nesmí přesáhnout objednané ({Kg.Format(line.OrderedKg)}).");
            line.LoadedKg = decimal.Round(loaded, 1);
        }
        Change(RouteTaskStatus.NaCeste, RouteTaskStatus.Planovano);
        SupplyRequest.MarkLoaded();
    }

    public bool HasShortage() => LineList.Any(l => l.Shortage > 0);

    public override void MarkOnTheWay() =>
        throw new DomainException("Vyzvednutí přejde do stavu „Na cestě“ až potvrzením naložení.");
}

/// <summary>Výsledek nahlášení zpoždění (UC-19).</summary>
public sealed record DelayResult(
    IReadOnlyList<(RouteTask Task, DateTime OldTime, DateTime NewTime)> Shifted,
    IReadOnlyList<RouteTask> Overflow)
{
    public bool HasOverflow => Overflow.Count > 0;
}

/// <summary>Denní plán jízd jednoho řidiče.</summary>
public class DailyRoute : BaseEntity
{
    public const int MaxDelayMinutes = 600;
    public const decimal VehicleCapacityKg = 10_000m;

    public DateOnly Date { get; internal set; }
    public Employee Driver { get; internal set; } = null!;
    public RouteStatus Status { get; internal set; }
    internal List<RouteTask> TaskList { get; } = [];
    public IReadOnlyList<RouteTask> Tasks => TaskList.OrderBy(t => t.Sequence).ToList();

    internal DailyRoute() { }

    public DailyRoute(DateOnly date, Employee driver)
    {
        if (driver.Role != Role.Driver) throw new DomainException("Plán jízd lze přiřadit jen řidiči.");
        Date = date;
        Driver = driver;
        Status = RouteStatus.Planovano;
    }

    public IEnumerable<RouteTask> PendingTasks => Tasks.Where(t => t.IsPending);
    public decimal LoadKg => TaskList.Where(t => t.IsPending).Sum(t => t.WeightKg);

    public void Add(RouteTask task)
    {
        if (Status == RouteStatus.Dokonceno) throw new DomainException("Do dokončeného plánu nelze přidávat úkoly.");
        task.Route = this;
        task.Sequence = TaskList.Count == 0 ? 1 : TaskList.Max(t => t.Sequence) + 1;
        TaskList.Add(task);
        MarkUpdated();
    }

    /// <summary>Zahájení trasy: rozvozy a jejich objednávky přejdou do stavu „Na cestě“.</summary>
    public void Start()
    {
        if (Status != RouteStatus.Planovano) throw new DomainException($"Trasu nelze zahájit (stav: {Status.Text()}).");
        Status = RouteStatus.Probiha;
        foreach (var d in TaskList.OfType<DeliveryTask>().Where(t => t.Status == RouteTaskStatus.Planovano))
        {
            d.MarkOnTheWay();
            d.Order.MarkOnTheWay();
        }
        MarkUpdated();
    }

    /// <summary>UC-19 krok 3–4: posune časy nedokončených zastávek a vrátí ty, které překročí pracovní dobu.</summary>
    public DelayResult ApplyDelay(int minutes, WorkingHours workingHours)
    {
        if (Status != RouteStatus.Probiha) throw new DomainException("Zpoždění lze nahlásit jen u probíhající trasy.");
        if (minutes is < 1 or > MaxDelayMinutes) throw new DomainException($"Zpoždění musí být 1–{MaxDelayMinutes} minut.");
        var pending = PendingTasks.Where(t => t.PlannedTime is not null).ToList();
        if (pending.Count == 0) throw new DomainException("Trasa nemá žádnou nedokončenou zastávku.");

        var shifted = new List<(RouteTask, DateTime, DateTime)>();
        var overflow = new List<RouteTask>();
        foreach (var task in pending)
        {
            var old = task.PlannedTime!.Value;
            var updated = old.AddMinutes(minutes);
            task.SetPlannedTime(updated);
            if (workingHours.Contains(updated)) shifted.Add((task, old, updated));
            else overflow.Add(task);
        }
        MarkUpdated();
        return new DelayResult(shifted, overflow);
    }

    /// <summary>UC-19 alt. 4.3–4.4: odebere zastávku z dnešní trasy (stav „Přesunuto“).</summary>
    public void Remove(RouteTask task, DateOnly postponeTo)
    {
        task.Postpone(postponeTo);
        Recalculate();
    }

    /// <summary>Přečísluje nedokončené zastávky za dokončenými.</summary>
    public void Recalculate()
    {
        var seq = 1;
        foreach (var t in TaskList.Where(t => !t.IsPending).OrderBy(t => t.Sequence)) t.Sequence = seq++;
        foreach (var t in TaskList.Where(t => t.IsPending).OrderBy(t => t.PlannedTime ?? DateTime.MaxValue)) t.Sequence = seq++;
        MarkUpdated();
    }

    /// <summary>Trasa se dokončí, když už nemá žádnou nedokončenou zastávku.</summary>
    public bool TryComplete()
    {
        if (Status != RouteStatus.Probiha || TaskList.Any(t => t.IsPending)) return false;
        Status = RouteStatus.Dokonceno;
        MarkUpdated();
        return true;
    }
}
