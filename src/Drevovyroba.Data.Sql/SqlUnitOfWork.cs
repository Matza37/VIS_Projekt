using System.Data;
using Drevovyroba.Data.Sql.Mappers;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Events;
using Drevovyroba.Domain.Persistence;
using Npgsql;

namespace Drevovyroba.Data.Sql;

/// <summary>Identity Map – v rámci jedné Unit of Work je každý záznam načten jen jednou (jedna instance).</summary>
public sealed class IdentityMap
{
    private readonly Dictionary<(Type, int), object> _map = new();

    public bool TryGet<T>(int id, out T entity) where T : class
    {
        if (_map.TryGetValue((typeof(T), id), out var o)) { entity = (T)o; return true; }
        entity = null!;
        return false;
    }

    public void Add<T>(int id, T entity) where T : class => _map[(typeof(T), id)] = entity;
    public int Count => _map.Count;
}

/// <summary>Společné rozhraní mapperů pro Unit of Work.</summary>
internal interface ISqlMapper
{
    IEnumerable<TableRow> ToRowsUntyped(BaseEntity entity);
}

/// <summary>Unit of Work nad PostgreSQL: jedna transakce, sledování změn porovnáním se stavem při načtení.</summary>
public sealed class SqlUnitOfWork : IUnitOfWork
{
    private readonly NpgsqlConnection _connection;
    private NpgsqlTransaction? _transaction;
    private bool _committed;

    private sealed record Tracked(ISqlMapper Mapper, BaseEntity Entity, List<(string Table, int Id, Dictionary<string, object?> Values)> Snapshot);

    private readonly List<Tracked> _loaded = [];
    private readonly List<(ISqlMapper Mapper, BaseEntity Entity)> _new = [];
    private readonly List<BaseEntity> _removed = [];
    private readonly List<DomainEvent> _events = [];
    private readonly List<Action> _afterCommit = [];
    private readonly Dictionary<Type, ISqlMapper> _mappersByType = new();

    public IdentityMap IdentityMap { get; } = new();
    public string StorageName => "SQL";

    public ICustomerRepository Customers { get; }
    public IEmployeeRepository Employees { get; }
    public IProductRepository Products { get; }
    public IRawMaterialRepository RawMaterials { get; }
    public ISupplierRepository Suppliers { get; }
    public IOrderRepository Orders { get; }
    public IProductionTaskRepository ProductionTasks { get; }
    public IMachineRepository Machines { get; }
    public IFaultLogRepository FaultLogs { get; }
    public ISupplyRequestRepository SupplyRequests { get; }
    public IRouteRepository Routes { get; }
    public INotificationRepository Notifications { get; }
    public ICommunicationLogRepository CommunicationLogs { get; }
    public IAuditLogRepository AuditLogs { get; }
    public ISequenceRepository Sequences { get; }

    public SqlUnitOfWork(DbConnectionFactory factory)
    {
        _connection = factory.Open();
        _transaction = _connection.BeginTransaction(IsolationLevel.ReadCommitted);

        Customers = Register(new SqlCustomerMapper(this));
        Employees = Register(new SqlEmployeeMapper(this));
        Products = Register(new SqlProductMapper(this));
        RawMaterials = Register(new SqlRawMaterialMapper(this));
        Suppliers = Register(new SqlSupplierMapper(this));
        Orders = Register(new SqlOrderMapper(this));
        ProductionTasks = Register(new SqlProductionTaskMapper(this));
        Machines = Register(new SqlMachineMapper(this));
        FaultLogs = Register(new SqlFaultLogMapper(this));
        SupplyRequests = Register(new SqlSupplyRequestMapper(this));
        Routes = Register(new SqlRouteMapper(this));
        Notifications = Register(new SqlNotificationMapper(this));
        CommunicationLogs = Register(new SqlCommunicationLogMapper(this));
        AuditLogs = Register(new SqlAuditLogMapper(this));
        Sequences = new SqlSequenceGateway(this);
    }

    private T Register<T>(T mapper) where T : ISqlMapper
    {
        var entityType = mapper.GetType().BaseType!.GetGenericArguments()[0];
        _mappersByType[entityType] = mapper;
        return mapper;
    }

    // ---------- přístup k DB (parametrizované příkazy) ----------

    internal NpgsqlCommand CreateCommand(string sql, IEnumerable<NpgsqlParameter> parameters)
    {
        var cmd = new NpgsqlCommand(sql, _connection, _transaction);
        foreach (var p in parameters) cmd.Parameters.Add(p);
        SqlCommandLog.Add(cmd);
        return cmd;
    }

    /// <summary>Načte všechny řádky do paměti (reader se hned zavře – Npgsql nepodporuje více otevřených readerů).</summary>
    internal List<Row> Query(string sql, params NpgsqlParameter[] parameters)
    {
        using var cmd = CreateCommand(sql, parameters);
        using var reader = cmd.ExecuteReader();
        var rows = new List<Row>();
        while (reader.Read())
        {
            var values = new Dictionary<string, object?>(reader.FieldCount);
            for (var i = 0; i < reader.FieldCount; i++) values[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(new Row(values));
        }
        return rows;
    }

    internal object? Scalar(string sql, params NpgsqlParameter[] parameters)
    {
        using var cmd = CreateCommand(sql, parameters);
        return cmd.ExecuteScalar();
    }

    internal int Execute(string sql, params NpgsqlParameter[] parameters)
    {
        using var cmd = CreateCommand(sql, parameters);
        return cmd.ExecuteNonQuery();
    }

    // ---------- Unit of Work ----------

    internal void TrackLoaded(ISqlMapper mapper, BaseEntity entity) =>
        _loaded.Add(new Tracked(mapper, entity, Snapshot(mapper, entity)));

    private static List<(string, int, Dictionary<string, object?>)> Snapshot(ISqlMapper mapper, BaseEntity entity) =>
        mapper.ToRowsUntyped(entity).Where(r => !r.InsertOnly).Select(r => (r.Table, r.ResolvedId, r.Resolve())).ToList();

    public void RegisterNew(BaseEntity entity)
    {
        if (_new.Any(n => ReferenceEquals(n.Entity, entity))) return;
        _new.Add((MapperFor(entity), entity));
    }

    public void RegisterRemoved(BaseEntity entity) => _removed.Add(entity);

    private ISqlMapper MapperFor(BaseEntity entity)
    {
        for (var t = entity.GetType(); t is not null; t = t.BaseType)
            if (_mappersByType.TryGetValue(t, out var m)) return m;
        throw new InvalidOperationException($"Pro typ {entity.GetType().Name} neexistuje mapper.");
    }

    public void AddEvent(DomainEvent domainEvent) => _events.Add(domainEvent);

    public IReadOnlyList<DomainEvent> DequeueEvents()
    {
        var list = _events.ToList();
        _events.Clear();
        return list;
    }

    public void AfterCommit(Action action) => _afterCommit.Add(action);

    public IReadOnlyList<Action> DequeueAfterCommitActions()
    {
        var list = _afterCommit.ToList();
        _afterCommit.Clear();
        return list;
    }

    public CommitResult Commit()
    {
        if (_transaction is null) throw new InvalidOperationException("Unit of Work už byla ukončena.");
        var changes = new List<string>();
        try
        {
            // 1) nové entity (v pořadí registrace – předek před potomky, cizí klíče se dopočítají)
            foreach (var (mapper, entity) in _new)
                foreach (var row in mapper.ToRowsUntyped(entity))
                    changes.Add(Insert(row));

            // 2) změněné entity – porovnání se snímkem při načtení
            foreach (var t in _loaded.Where(t => !_removed.Contains(t.Entity)))
            {
                var current = t.Mapper.ToRowsUntyped(t.Entity).Where(r => !r.InsertOnly).ToList();
                foreach (var row in current)
                {
                    var id = row.ResolvedId;
                    var old = t.Snapshot.FirstOrDefault(s => s.Table == row.Table && s.Id == id);
                    if (id == 0 || old.Values is null) { changes.Add(Insert(row)); continue; }
                    if (Update(row, old.Values) is { } change) changes.Add(change);
                }
                foreach (var gone in t.Snapshot.Where(s => !current.Any(c => c.Table == s.Table && c.ResolvedId == s.Id)).Reverse())
                {
                    Execute($"DELETE FROM {gone.Table} WHERE id = @id", SqlValue.Param("id", gone.Id));
                    changes.Add($"{gone.Table} #{gone.Id}: smazáno");
                }
            }

            // 3) odebrané entity
            foreach (var e in _removed)
            {
                var rows = MapperFor(e).ToRowsUntyped(e).Reverse();
                foreach (var r in rows.Where(r => !r.InsertOnly))
                {
                    Execute($"DELETE FROM {r.Table} WHERE id = @id", SqlValue.Param("id", r.ResolvedId));
                    changes.Add($"{r.Table} #{r.ResolvedId}: smazáno");
                }
            }

            _transaction.Commit();
            _committed = true;
            _transaction = null;
            return new CommitResult(changes.Where(c => c.Length > 0).ToList());
        }
        catch
        {
            Rollback();
            throw;
        }
    }

    private string Insert(TableRow row)
    {
        var values = row.Resolve();
        var assignId = !row.IdFromParent && !row.InsertOnly;
        var cols = values.Keys.Where(c => !(assignId && c == "id")).ToList();
        var sql = $"INSERT INTO {row.Table} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", cols.Select(c => "@" + c))})"
                  + (assignId ? " RETURNING id" : "");
        var ps = cols.Select(c => SqlValue.Param(c, values[c])).ToArray();
        if (assignId)
        {
            var id = Convert.ToInt32(Scalar(sql, ps));
            row.SetId?.Invoke(id);
            values["id"] = id;
        }
        else Execute(sql, ps);
        if (row.InsertOnly) return "";
        var summary = string.Join(", ", values.Where(kv => kv.Key is not ("id" or "created_at" or "updated_at" or "password_hash" or "password_salt") && kv.Value is not null)
            .Take(5).Select(kv => $"{kv.Key}={SqlValue.Text(kv.Value)}"));
        return $"{row.Table} #{values["id"]}: nový záznam ({summary})";
    }

    private string? Update(TableRow row, Dictionary<string, object?> old)
    {
        var values = row.Resolve();
        var changed = values.Where(kv => kv.Key != "id" && (!old.TryGetValue(kv.Key, out var o) || !SqlValue.Same(o, kv.Value))).ToList();
        if (changed.Count == 0) return null;
        var id = values["id"];
        var sql = $"UPDATE {row.Table} SET {string.Join(", ", changed.Select(kv => $"{kv.Key} = @{kv.Key}"))} WHERE id = @id";
        Execute(sql, changed.Select(kv => SqlValue.Param(kv.Key, kv.Value)).Append(SqlValue.Param("id", id)).ToArray());
        var visible = changed.Where(kv => kv.Key is not ("updated_at" or "created_at" or "password_hash" or "password_salt")).ToList();
        if (visible.Count == 0) return null;
        return $"{row.Table} #{id}: " + string.Join(", ", visible.Select(kv => $"{kv.Key} {SqlValue.Text(old.GetValueOrDefault(kv.Key))} → {SqlValue.Text(kv.Value)}"));
    }

    public void Rollback()
    {
        try { _transaction?.Rollback(); } catch { /* spojení už může být zavřené */ }
        _transaction = null;
    }

    public void Dispose()
    {
        if (!_committed) Rollback();
        _connection.Dispose();
    }
}
