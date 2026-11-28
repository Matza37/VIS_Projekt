using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Data.Json.Mappers;

/// <summary>Inheritance Mappers pro Single Table Inheritance (route_tasks.json, taskType "D"/"P"). Template Method.</summary>
internal abstract class JsonRouteTaskMapperBase(JsonUnitOfWork uow)
{
    protected JsonUnitOfWork Uow { get; } = uow;
    public abstract string Discriminator { get; }
    public abstract bool Handles(RouteTask task);
    protected abstract RouteTask CreateInstance(RouteTaskRecord r);
    protected abstract void FillSpecific(RouteTaskRecord r, RouteTask task);
    protected virtual IEnumerable<JsonEntry> DependentRecords(RouteTask task) => [];

    public RouteTask Map(RouteTaskRecord r)
    {
        var t = CreateInstance(r);
        t.Id = r.Id;
        t.Sequence = r.Sequence;
        t.PlannedTime = r.PlannedTime;
        t.DistanceKm = r.DistanceKm;
        t.Status = Enum.Parse<RouteTaskStatus>(r.Status);
        t.PostponedTo = r.PostponedTo;
        t.CreatedAt = r.CreatedAt;
        t.UpdatedAt = r.UpdatedAt;
        return t;
    }

    public IEnumerable<JsonEntry> ToRecords(RouteTask t, DailyRoute route)
    {
        var r = new RouteTaskRecord
        {
            Id = t.Id, DailyRouteId = route.Id, TaskType = Discriminator, Sequence = t.Sequence, PlannedTime = t.PlannedTime,
            DistanceKm = t.DistanceKm, Status = t.Status.ToString(), PostponedTo = t.PostponedTo, CreatedAt = t.CreatedAt, UpdatedAt = t.UpdatedAt
        };
        FillSpecific(r, t);
        yield return new JsonEntry("route_tasks", r, id => t.Id = id);
        foreach (var d in DependentRecords(t)) yield return d;
    }
}

internal sealed class JsonDeliveryTaskMapper(JsonUnitOfWork uow) : JsonRouteTaskMapperBase(uow)
{
    public override string Discriminator => "D";
    public override bool Handles(RouteTask task) => task is DeliveryTask;
    protected override RouteTask CreateInstance(RouteTaskRecord r) => new DeliveryTask { Order = Uow.Orders.GetById(r.OrderId!.Value)! };
    protected override void FillSpecific(RouteTaskRecord r, RouteTask task) => r.OrderId = ((DeliveryTask)task).Order.Id;
}

internal sealed class JsonPickupTaskMapper(JsonUnitOfWork uow) : JsonRouteTaskMapperBase(uow)
{
    public override string Discriminator => "P";
    public override bool Handles(RouteTask task) => task is PickupTask;

    protected override RouteTask CreateInstance(RouteTaskRecord r)
    {
        var t = new PickupTask { SupplyRequest = Uow.SupplyRequests.GetById(r.SupplyRequestId!.Value)! };
        foreach (var l in Uow.Store.Table<PickupTaskLineRecord>("pickup_task_lines").Where(l => l.RouteTaskId == r.Id).OrderBy(l => l.Id).ToList())
            t.LineList.Add(new PickupTaskLine { Id = l.Id, RawMaterial = Uow.RawMaterials.GetById(l.RawMaterialId)!, OrderedKg = l.OrderedKg, LoadedKg = l.LoadedKg });
        return t;
    }

    protected override void FillSpecific(RouteTaskRecord r, RouteTask task) => r.SupplyRequestId = ((PickupTask)task).SupplyRequest.Id;

    protected override IEnumerable<JsonEntry> DependentRecords(RouteTask task) => ((PickupTask)task).LineList.Select(l =>
        new JsonEntry("pickup_task_lines", new PickupTaskLineRecord
            { Id = l.Id, RouteTaskId = task.Id, RawMaterialId = l.RawMaterial.Id, OrderedKg = l.OrderedKg, LoadedKg = l.LoadedKg }, id => l.Id = id));
}

internal sealed class JsonRouteMapper : JsonMapperBase<DailyRoute, DailyRouteRecord>, IRouteRepository
{
    private readonly JsonRouteTaskMapperBase[] _taskMappers;

    public JsonRouteMapper(JsonUnitOfWork uow) : base(uow) => _taskMappers = [new JsonDeliveryTaskMapper(uow), new JsonPickupTaskMapper(uow)];

    protected override string Table => "daily_routes";

    protected override DailyRoute Map(DailyRouteRecord r)
    {
        var route = new DailyRoute
        {
            Date = r.RouteDate, Driver = Uow.Employees.GetById(r.DriverId)!, Status = Parse<RouteStatus>(r.Status),
            CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt
        };
        foreach (var t in RecordsOf<RouteTaskRecord>("route_tasks").Where(t => t.DailyRouteId == r.Id).OrderBy(t => t.Sequence).ThenBy(t => t.Id).ToList())
        {
            var task = _taskMappers.First(m => m.Discriminator == t.TaskType).Map(t);
            task.Route = route;
            route.TaskList.Add(task);
        }
        return route;
    }

    public override IEnumerable<JsonEntry> ToRecords(DailyRoute route)
    {
        yield return Entry("daily_routes", new DailyRouteRecord
            { Id = route.Id, RouteDate = route.Date, DriverId = route.Driver.Id, Status = route.Status.ToString(), CreatedAt = route.CreatedAt, UpdatedAt = route.UpdatedAt }, route);
        foreach (var task in route.TaskList)
            foreach (var e in _taskMappers.First(m => m.Handles(task)).ToRecords(task, route))
                yield return e;
    }

    public IReadOnlyList<DailyRoute> GetByDate(DateOnly date) => Find(r => r.RouteDate == date);
    public DailyRoute? GetByDriverAndDate(int driverId, DateOnly date) => Find(r => r.DriverId == driverId && r.RouteDate == date).FirstOrDefault();

    public DailyRoute? GetByTaskId(int routeTaskId) =>
        RecordsOf<RouteTaskRecord>("route_tasks").FirstOrDefault(t => t.Id == routeTaskId) is { } t ? GetById(t.DailyRouteId) : null;

    public (IReadOnlySet<int> OrderIds, IReadOnlySet<int> SupplyRequestIds) GetScheduledReferences()
    {
        var pending = RecordsOf<RouteTaskRecord>("route_tasks").Where(t => t.Status is nameof(RouteTaskStatus.Planovano) or nameof(RouteTaskStatus.NaCeste)).ToList();
        return (pending.Where(t => t.OrderId is not null).Select(t => t.OrderId!.Value).ToHashSet(),
                pending.Where(t => t.SupplyRequestId is not null).Select(t => t.SupplyRequestId!.Value).ToHashSet());
    }
}
