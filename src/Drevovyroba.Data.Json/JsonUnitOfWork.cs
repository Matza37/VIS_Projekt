using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Drevovyroba.Data.Json.Mappers;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Events;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Data.Json;

/// <summary>Identity Map – v rámci jedné Unit of Work je každý záznam načten jen jednou.</summary>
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
}

/// <summary>Záznam k zápisu do tabulky (JSON souboru).</summary>
public sealed record JsonEntry(string Table, IJsonRecord Record, Action<int>? SetId = null)
{
    /// <summary>Id přebírá od předka (Class Table Inheritance) – nepřiděluje se z čítače.</summary>
    public bool IdFromParent { get; init; }
    /// <summary>Jen vložení s novou entitou (receptura).</summary>
    public bool InsertOnly { get; init; }
}

internal interface IJsonMapper
{
    IEnumerable<JsonEntry> ToRecordsUntyped(BaseEntity entity);
}

/// <summary>
/// Unit of Work nad JSON soubory. Po dobu života drží souborový zámek (souběh webu a konzole),
/// data čte z disku znovu pro každou Unit of Work a zapisuje je až při Commit.
/// </summary>
public sealed class JsonUnitOfWork : IUnitOfWork
{
    private readonly FileStream _lock;
    private sealed record Tracked(IJsonMapper Mapper, BaseEntity Entity, Dictionary<(string, int), JsonObject> Snapshot);

    private readonly List<Tracked> _loaded = [];
    private readonly List<(IJsonMapper Mapper, BaseEntity Entity)> _new = [];
    private readonly List<BaseEntity> _removed = [];
    private readonly List<DomainEvent> _events = [];
    private readonly List<Action> _afterCommit = [];
    private readonly Dictionary<Type, IJsonMapper> _mappersByType = new();

    internal JsonFileStore Store { get; }
    public IdentityMap IdentityMap { get; } = new();
    public string StorageName => "JSON";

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

    public JsonUnitOfWork(string directory)
    {
        Directory.CreateDirectory(directory);
        _lock = AcquireLock(Path.Combine(directory, ".lock"));
        Store = new JsonFileStore(directory);

        Customers = Register(new JsonCustomerMapper(this));
        Employees = Register(new JsonEmployeeMapper(this));
        Products = Register(new JsonProductMapper(this));
        RawMaterials = Register(new JsonRawMaterialMapper(this));
        Suppliers = Register(new JsonSupplierMapper(this));
        Orders = Register(new JsonOrderMapper(this));
        ProductionTasks = Register(new JsonProductionTaskMapper(this));
        Machines = Register(new JsonMachineMapper(this));
        FaultLogs = Register(new JsonFaultLogMapper(this));
        SupplyRequests = Register(new JsonSupplyRequestMapper(this));
        Routes = Register(new JsonRouteMapper(this));
        Notifications = Register(new JsonNotificationMapper(this));
        CommunicationLogs = Register(new JsonCommunicationLogMapper(this));
        AuditLogs = Register(new JsonAuditLogMapper(this));
        Sequences = new JsonSequenceGateway(Store);
    }

    /// <summary>Výhradní zámek (FileShare.None) – při obsazení až 50× opakuje po 100 ms.</summary>
    private static FileStream AcquireLock(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 50) { Thread.Sleep(100); }
        }
    }

    private T Register<T>(T mapper) where T : IJsonMapper
    {
        _mappersByType[mapper.GetType().BaseType!.GetGenericArguments()[0]] = mapper;
        return mapper;
    }

    internal void TrackLoaded(IJsonMapper mapper, BaseEntity entity) =>
        _loaded.Add(new Tracked(mapper, entity, Snapshot(mapper.ToRecordsUntyped(entity))));

    private static Dictionary<(string, int), JsonObject> Snapshot(IEnumerable<JsonEntry> entries) =>
        entries.Where(e => !e.InsertOnly).ToDictionary(e => (e.Table, e.Record.Id), e => ToNode(e.Record));

    private static JsonObject ToNode(IJsonRecord r) => JsonSerializer.SerializeToNode(r, r.GetType(), JsonFileStore.Options)!.AsObject();

    public void RegisterNew(BaseEntity entity)
    {
        if (_new.Any(n => ReferenceEquals(n.Entity, entity))) return;
        _new.Add((MapperFor(entity), entity));
    }

    public void RegisterRemoved(BaseEntity entity) => _removed.Add(entity);

    private IJsonMapper MapperFor(BaseEntity entity)
    {
        for (var t = entity.GetType(); t is not null; t = t.BaseType)
            if (_mappersByType.TryGetValue(t, out var m)) return m;
        throw new InvalidOperationException($"Pro typ {entity.GetType().Name} neexistuje mapper.");
    }

    public void AddEvent(DomainEvent domainEvent) => _events.Add(domainEvent);
    public IReadOnlyList<DomainEvent> DequeueEvents() { var l = _events.ToList(); _events.Clear(); return l; }
    public void AfterCommit(Action action) => _afterCommit.Add(action);
    public IReadOnlyList<Action> DequeueAfterCommitActions() { var l = _afterCommit.ToList(); _afterCommit.Clear(); return l; }

    /// <summary>Přidělí Id novým záznamům (předek první) a vrátí výsledné záznamy.</summary>
    private List<JsonEntry> Materialize(IJsonMapper mapper, BaseEntity entity)
    {
        while (true)
        {
            var entries = mapper.ToRecordsUntyped(entity).ToList();
            var missing = entries.FirstOrDefault(e => e.Record.Id == 0 && !e.IdFromParent && !e.InsertOnly);
            if (missing is null) return entries;
            missing.SetId!(Store.NextId(missing.Table));
        }
    }

    public CommitResult Commit()
    {
        var changes = new List<string>();
        foreach (var (mapper, entity) in _new)
            foreach (var e in Materialize(mapper, entity))
            {
                Store.Insert(e.Table, e.Record);
                if (!e.InsertOnly) changes.Add(InsertText(e));
            }

        foreach (var t in _loaded.Where(t => !_removed.Contains(t.Entity)))
        {
            var current = Materialize(t.Mapper, t.Entity).Where(e => !e.InsertOnly).ToList();
            foreach (var e in current)
            {
                var node = ToNode(e.Record);
                if (!t.Snapshot.TryGetValue((e.Table, e.Record.Id), out var old))
                {
                    Store.Insert(e.Table, e.Record);
                    changes.Add(InsertText(e));
                }
                else if (Diff(old, node) is { Count: > 0 } diff)
                {
                    Store.Replace(e.Table, e.Record);
                    var visible = diff.Where(d => d.Key is not ("updatedAt" or "createdAt" or "passwordHash" or "passwordSalt")).ToList();
                    if (visible.Count > 0)
                        changes.Add($"{e.Table} #{e.Record.Id}: " + string.Join(", ", visible.Select(d => $"{d.Key} {d.Old} → {d.New}")));
                }
            }
            foreach (var gone in t.Snapshot.Keys.Where(k => !current.Any(c => c.Table == k.Item1 && c.Record.Id == k.Item2)))
            {
                Store.Delete(gone.Item1, gone.Item2);
                changes.Add($"{gone.Item1} #{gone.Item2}: smazáno");
            }
        }

        foreach (var entity in _removed)
            foreach (var e in MapperFor(entity).ToRecordsUntyped(entity).Where(e => !e.InsertOnly))
            {
                Store.Delete(e.Table, e.Record.Id);
                changes.Add($"{e.Table} #{e.Record.Id}: smazáno");
            }

        Store.Save();
        _new.Clear();
        _loaded.Clear();
        _removed.Clear();
        return new CommitResult(changes);
    }

    private static string InsertText(JsonEntry e)
    {
        var node = ToNode(e.Record);
        var summary = string.Join(", ", node.Where(kv => kv.Key is not ("id" or "createdAt" or "updatedAt" or "passwordHash" or "passwordSalt") && kv.Value is not null)
            .Take(5).Select(kv => $"{kv.Key}={Text(kv.Value)}"));
        return $"{e.Table} #{e.Record.Id}: nový záznam ({summary})";
    }

    private static List<(string Key, string Old, string New)> Diff(JsonObject old, JsonObject current) =>
        current.Where(kv => !JsonNode.DeepEquals(old[kv.Key], kv.Value))
            .Select(kv => (kv.Key, Text(old[kv.Key]), Text(kv.Value))).ToList();

    private static string Text(JsonNode? n) => n switch
    {
        null => "null",
        JsonValue v when v.TryGetValue<string>(out var s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) && s.Contains('T')
            ? dt.ToString("d.M.yyyy HH:mm", CultureInfo.InvariantCulture) : s,
        _ => n.ToJsonString()
    };

    public void Rollback()
    {
        _new.Clear();
        _loaded.Clear();
        _removed.Clear();
    }

    public void Dispose() => _lock.Dispose();
}
