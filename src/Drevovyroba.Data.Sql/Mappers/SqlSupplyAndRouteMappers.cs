using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Data.Sql.Mappers;

internal sealed class SqlSupplyRequestMapper(SqlUnitOfWork uow) : SqlMapperBase<SupplyRequest>(uow), ISupplyRequestRepository
{
    protected override string SelectSql => "SELECT * FROM supply_requests";

    protected override SupplyRequest Map(Row r)
    {
        var s = new SupplyRequest { Supplier = Uow.Suppliers.GetById(r.Int("supplier_id"))!, Status = r.Enum<SupplyRequestStatus>("status") };
        SetTimestamps(s, r);
        return s;
    }

    protected override void LoadDependents(IReadOnlyList<SupplyRequest> requests)
    {
        foreach (var r in Uow.Query("SELECT * FROM supply_request_items WHERE supply_request_id = ANY(@ids) ORDER BY id",
                     P("ids", requests.Select(x => x.Id).ToArray())))
            requests.First(x => x.Id == r.Int("supply_request_id")).ItemList.Add(new SupplyRequestItem
            {
                Id = r.Int("id"), RawMaterial = Uow.RawMaterials.GetById(r.Int("raw_material_id"))!, QuantityKg = r.Dec("quantity_kg")
            });
    }

    public override IEnumerable<TableRow> ToRows(SupplyRequest s)
    {
        yield return Row("supply_requests", s).Set("supplier_id", Fk(s.Supplier)).Set("status", s.Status.ToString())
            .Set("created_at", s.CreatedAt).Set("updated_at", s.UpdatedAt);
        foreach (var i in s.ItemList)
            yield return new TableRow("supply_request_items", id => i.Id = id).Set("id", (Func<object?>)(() => i.Id))
                .Set("supply_request_id", Fk(s)).Set("raw_material_id", Fk(i.RawMaterial)).Set("quantity_kg", i.QuantityKg);
    }

    public IReadOnlyList<SupplyRequest> GetByStatus(params SupplyRequestStatus[] statuses) =>
        Find("WHERE status = ANY(@s)", P("s", statuses.Select(s => s.ToString()).ToArray()));
}

/// <summary>
/// Inheritance Mappers pro Single Table Inheritance (route_tasks.task_type).
/// Template Method: <see cref="Map"/> a <see cref="ToRows"/> řeší společné sloupce, potomci jen své.
/// </summary>
internal abstract class RouteTaskMapperBase(SqlUnitOfWork uow)
{
    protected SqlUnitOfWork Uow { get; } = uow;
    public abstract string Discriminator { get; }
    public abstract bool Handles(RouteTask task);

    protected abstract RouteTask CreateInstance(Row row, IReadOnlyList<Row> lines);
    protected abstract void FillSpecific(TableRow row, RouteTask task);
    protected virtual IEnumerable<TableRow> DependentRows(RouteTask task) => [];

    /// <summary>Šablonová metoda načtení.</summary>
    public RouteTask Map(Row r, IReadOnlyList<Row> lines)
    {
        var t = CreateInstance(r, lines);
        t.Id = r.Int("id");
        t.Sequence = r.Int("sequence");
        t.PlannedTime = r.TimeN("planned_time");
        t.DistanceKm = r.DecN("distance_km") ?? 0;
        t.Status = r.Enum<RouteTaskStatus>("status");
        t.PostponedTo = r.DateN("postponed_to");
        t.CreatedAt = r.Time("created_at");
        t.UpdatedAt = r.Time("updated_at");
        return t;
    }

    /// <summary>Šablonová metoda zápisu.</summary>
    public IEnumerable<TableRow> ToRows(RouteTask t, DailyRoute route)
    {
        var row = new TableRow("route_tasks", id => t.Id = id).Set("id", (Func<object?>)(() => t.Id))
            .Set("daily_route_id", (Func<object?>)(() => route.Id)).Set("task_type", Discriminator).Set("sequence", t.Sequence)
            .Set("planned_time", t.PlannedTime).Set("distance_km", t.DistanceKm).Set("status", t.Status.ToString())
            .Set("order_id", null).Set("supply_request_id", null).Set("postponed_to", t.PostponedTo)
            .Set("created_at", t.CreatedAt).Set("updated_at", t.UpdatedAt);
        FillSpecific(row, t);
        yield return row;
        foreach (var d in DependentRows(t)) yield return d;
    }

    protected static object? Fk(BaseEntity e) => (Func<object?>)(() => e.Id);
}

internal sealed class DeliveryTaskMapper(SqlUnitOfWork uow) : RouteTaskMapperBase(uow)
{
    public override string Discriminator => "D";
    public override bool Handles(RouteTask task) => task is DeliveryTask;

    protected override RouteTask CreateInstance(Row r, IReadOnlyList<Row> lines) =>
        new DeliveryTask { Order = Uow.Orders.GetById(r.Int("order_id"))! };

    protected override void FillSpecific(TableRow row, RouteTask task) => row.Set("order_id", Fk(((DeliveryTask)task).Order));
}

internal sealed class PickupTaskMapper(SqlUnitOfWork uow) : RouteTaskMapperBase(uow)
{
    public override string Discriminator => "P";
    public override bool Handles(RouteTask task) => task is PickupTask;

    protected override RouteTask CreateInstance(Row r, IReadOnlyList<Row> lines)
    {
        var t = new PickupTask { SupplyRequest = Uow.SupplyRequests.GetById(r.Int("supply_request_id"))! };
        foreach (var l in lines.Where(l => l.Int("route_task_id") == r.Int("id")))
            t.LineList.Add(new PickupTaskLine
            {
                Id = l.Int("id"), RawMaterial = Uow.RawMaterials.GetById(l.Int("raw_material_id"))!,
                OrderedKg = l.Dec("ordered_kg"), LoadedKg = l.DecN("loaded_kg")
            });
        return t;
    }

    protected override void FillSpecific(TableRow row, RouteTask task) => row.Set("supply_request_id", Fk(((PickupTask)task).SupplyRequest));

    protected override IEnumerable<TableRow> DependentRows(RouteTask task) => ((PickupTask)task).LineList.Select(l =>
        new TableRow("pickup_task_lines", id => l.Id = id).Set("id", (Func<object?>)(() => l.Id))
            .Set("route_task_id", Fk(task)).Set("raw_material_id", Fk(l.RawMaterial)).Set("ordered_kg", l.OrderedKg).Set("loaded_kg", l.LoadedKg));
}

/// <summary>Mapper agregátu Denní plán jízd (daily_routes + route_tasks + pickup_task_lines).</summary>
internal sealed class SqlRouteMapper : SqlMapperBase<DailyRoute>, IRouteRepository
{
    private readonly RouteTaskMapperBase[] _taskMappers;

    public SqlRouteMapper(SqlUnitOfWork uow) : base(uow) => _taskMappers = [new DeliveryTaskMapper(uow), new PickupTaskMapper(uow)];

    protected override string SelectSql => "SELECT * FROM daily_routes";

    protected override DailyRoute Map(Row r)
    {
        var route = new DailyRoute { Date = r.Date("route_date"), Driver = Uow.Employees.GetById(r.Int("driver_id"))!, Status = r.Enum<RouteStatus>("status") };
        SetTimestamps(route, r);
        return route;
    }

    protected override void LoadDependents(IReadOnlyList<DailyRoute> routes)
    {
        var tasks = Uow.Query("SELECT * FROM route_tasks WHERE daily_route_id = ANY(@ids) ORDER BY sequence, id", P("ids", routes.Select(r => r.Id).ToArray()));
        var lines = tasks.Count == 0 ? [] : Uow.Query("SELECT * FROM pickup_task_lines WHERE route_task_id = ANY(@ids) ORDER BY id",
            P("ids", tasks.Select(t => t.Int("id")).ToArray()));
        foreach (var row in tasks)
        {
            var route = routes.First(r => r.Id == row.Int("daily_route_id"));
            var task = _taskMappers.First(m => m.Discriminator == row.Str("task_type")).Map(row, lines);
            task.Route = route;
            route.TaskList.Add(task);
        }
    }

    public override IEnumerable<TableRow> ToRows(DailyRoute route)
    {
        yield return Row("daily_routes", route).Set("route_date", route.Date).Set("driver_id", Fk(route.Driver)).Set("status", route.Status.ToString())
            .Set("created_at", route.CreatedAt).Set("updated_at", route.UpdatedAt);
        foreach (var task in route.TaskList)
            foreach (var row in _taskMappers.First(m => m.Handles(task)).ToRows(task, route))
                yield return row;
    }

    public IReadOnlyList<DailyRoute> GetByDate(DateOnly date) => Find("WHERE route_date = @d", P("d", date));

    public DailyRoute? GetByDriverAndDate(int driverId, DateOnly date) =>
        Find("WHERE driver_id = @drv AND route_date = @d", P("drv", driverId), P("d", date)).FirstOrDefault();

    public DailyRoute? GetByTaskId(int routeTaskId) =>
        Uow.Scalar("SELECT daily_route_id FROM route_tasks WHERE id = @id", P("id", routeTaskId)) is int routeId ? GetById(routeId) : null;

    public (IReadOnlySet<int> OrderIds, IReadOnlySet<int> SupplyRequestIds) GetScheduledReferences()
    {
        var rows = Uow.Query("SELECT order_id, supply_request_id FROM route_tasks WHERE status IN ('Planovano','NaCeste')");
        return (rows.Where(r => r.IntN("order_id") is not null).Select(r => r.Int("order_id")).ToHashSet(),
                rows.Where(r => r.IntN("supply_request_id") is not null).Select(r => r.Int("supply_request_id")).ToHashSet());
    }
}
