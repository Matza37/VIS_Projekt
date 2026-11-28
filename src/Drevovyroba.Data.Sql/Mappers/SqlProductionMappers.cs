using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Data.Sql.Mappers;

internal sealed class SqlMachineMapper(SqlUnitOfWork uow) : SqlMapperBase<Machine>(uow), IMachineRepository
{
    protected override string SelectSql => "SELECT * FROM machines";

    protected override Machine Map(Row r)
    {
        var m = new Machine
        {
            Name = r.Str("name"), ProductionType = r.Enum<ProductType>("production_type"),
            CapacityKgPerHour = r.Dec("capacity_kg_per_hour"), Status = r.Enum<MachineStatus>("status")
        };
        SetTimestamps(m, r);
        return m;
    }

    public override IEnumerable<TableRow> ToRows(Machine m)
    {
        yield return Row("machines", m).Set("name", m.Name).Set("production_type", m.ProductionType.ToString())
            .Set("capacity_kg_per_hour", m.CapacityKgPerHour).Set("status", m.Status.ToString())
            .Set("created_at", m.CreatedAt).Set("updated_at", m.UpdatedAt);
    }
}

internal sealed class SqlProductionTaskMapper(SqlUnitOfWork uow) : SqlMapperBase<ProductionTask>(uow), IProductionTaskRepository
{
    private static readonly string[] OpenStatuses =
        [nameof(ProductionStatus.VeFronte), nameof(ProductionStatus.Probiha), nameof(ProductionStatus.Pozastaveno)];

    protected override string SelectSql => "SELECT * FROM production_tasks";

    protected override ProductionTask Map(Row r)
    {
        var t = new ProductionTask
        {
            Number = r.Str("number"),
            Product = Uow.Products.GetById(r.Int("product_id"))!,
            Order = r.IntN("order_id") is { } oid ? Uow.Orders.GetById(oid) : null,
            PlannedKg = r.Dec("planned_kg"), ActualKg = r.DecN("actual_kg"),
            Priority = r.Enum<Priority>("priority"), Status = r.Enum<ProductionStatus>("status"),
            Machine = r.IntN("machine_id") is { } mid ? Uow.Machines.GetById(mid) : null,
            Operator = r.IntN("operator_id") is { } eid ? Uow.Employees.GetById(eid) : null,
            StartedAt = r.TimeN("started_at"), EstimatedEnd = r.TimeN("estimated_end"), FinishedAt = r.TimeN("finished_at")
        };
        SetTimestamps(t, r);
        return t;
    }

    public override IEnumerable<TableRow> ToRows(ProductionTask t)
    {
        yield return Row("production_tasks", t).Set("number", t.Number).Set("product_id", Fk(t.Product)).Set("order_id", Fk(t.Order))
            .Set("planned_kg", t.PlannedKg).Set("actual_kg", t.ActualKg).Set("priority", t.Priority.ToString()).Set("status", t.Status.ToString())
            .Set("machine_id", Fk(t.Machine)).Set("operator_id", Fk(t.Operator)).Set("started_at", t.StartedAt)
            .Set("estimated_end", t.EstimatedEnd).Set("finished_at", t.FinishedAt)
            .Set("created_at", t.CreatedAt).Set("updated_at", t.UpdatedAt);
    }

    public IReadOnlyList<ProductionTask> GetOpen() => Find("WHERE status = ANY(@s)", P("s", OpenStatuses));
    public IReadOnlyList<ProductionTask> GetByOrder(int orderId) => Find("WHERE order_id = @o", P("o", orderId));
    public ProductionTask? GetActiveOnMachine(int machineId) =>
        Find("WHERE machine_id = @m AND status IN ('Probiha','Pozastaveno')", P("m", machineId)).FirstOrDefault();
}

internal sealed class SqlFaultLogMapper(SqlUnitOfWork uow) : SqlMapperBase<FaultLog>(uow), IFaultLogRepository
{
    protected override string SelectSql => "SELECT * FROM fault_logs";

    protected override FaultLog Map(Row r) => new()
    {
        Machine = Uow.Machines.GetById(r.Int("machine_id"))!,
        ProductionTask = r.IntN("production_task_id") is { } tid ? Uow.ProductionTasks.GetById(tid) : null,
        FaultType = r.Enum<FaultType>("fault_type"), DelayMinutes = r.IntN("delay_minutes"), Description = r.StrN("description"),
        ReportedBy = r.IntN("reported_by") is { } eid ? Uow.Employees.GetById(eid) : null,
        CreatedAt = r.Time("created_at"), UpdatedAt = r.Time("created_at")
    };

    public override IEnumerable<TableRow> ToRows(FaultLog f)
    {
        yield return Row("fault_logs", f).Set("machine_id", Fk(f.Machine)).Set("production_task_id", Fk(f.ProductionTask))
            .Set("fault_type", f.FaultType.ToString()).Set("delay_minutes", f.DelayMinutes).Set("description", f.Description)
            .Set("reported_by", Fk(f.ReportedBy)).Set("created_at", f.CreatedAt);
    }

    public IReadOnlyList<FaultLog> GetByMachine(int machineId) => Find("WHERE machine_id = @m", P("m", machineId));
}
