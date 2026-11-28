using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Drevovyroba.Data.Json;

/// <summary>
/// Souborové úložiště: data/json/&lt;tabulka&gt;.json + _sequences.json.
/// Tabulky se načítají při prvním přístupu a zapisují při Commit přes dočasný soubor a přejmenování.
/// </summary>
public sealed class JsonFileStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static readonly Dictionary<string, Type> TableTypes = new()
    {
        ["user_accounts"] = typeof(UserAccountRecord), ["customers"] = typeof(CustomerRecord), ["employees"] = typeof(EmployeeRecord),
        ["suppliers"] = typeof(SupplierRecord), ["raw_materials"] = typeof(RawMaterialRecord), ["products"] = typeof(ProductRecord),
        ["product_materials"] = typeof(ProductMaterialRecord), ["orders"] = typeof(OrderRecord), ["order_items"] = typeof(OrderItemRecord),
        ["machines"] = typeof(MachineRecord), ["production_tasks"] = typeof(ProductionTaskRecord), ["fault_logs"] = typeof(FaultLogRecord),
        ["supply_requests"] = typeof(SupplyRequestRecord), ["supply_request_items"] = typeof(SupplyRequestItemRecord),
        ["daily_routes"] = typeof(DailyRouteRecord), ["route_tasks"] = typeof(RouteTaskRecord), ["pickup_task_lines"] = typeof(PickupTaskLineRecord),
        ["notifications"] = typeof(NotificationRecord), ["communication_logs"] = typeof(CommunicationLogRecord), ["audit_logs"] = typeof(AuditLogRecord)
    };

    private readonly string _directory;
    private readonly Dictionary<string, List<IJsonRecord>> _tables = new();
    private readonly HashSet<string> _dirty = [];
    private JsonObject? _sequences;
    private bool _sequencesDirty;

    public JsonFileStore(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(directory);
    }


    public IEnumerable<T> Table<T>(string table) where T : IJsonRecord => Load(table).Cast<T>();

    private List<IJsonRecord> Load(string table)
    {
        if (_tables.TryGetValue(table, out var list)) return list;
        var path = Path.Combine(_directory, table + ".json");
        list = [];
        if (File.Exists(path))
        {
            var type = typeof(List<>).MakeGenericType(TableTypes[table]);
            var data = (IList?)JsonSerializer.Deserialize(File.ReadAllText(path), type, Options);
            if (data is not null) list.AddRange(data.Cast<IJsonRecord>());
        }
        _tables[table] = list;
        return list;
    }

    public void Insert(string table, IJsonRecord record) { Load(table).Add(record); _dirty.Add(table); }

    public void Replace(string table, IJsonRecord record)
    {
        var list = Load(table);
        var i = list.FindIndex(r => r.Id == record.Id);
        if (i >= 0) list[i] = record; else list.Add(record);
        _dirty.Add(table);
    }

    public void Delete(string table, int id) { Load(table).RemoveAll(r => r.Id == id); _dirty.Add(table); }

    public void DeleteWhere(string table, Func<IJsonRecord, bool> predicate) { Load(table).RemoveAll(r => predicate(r)); _dirty.Add(table); }

    // ---------- čítače (_sequences.json) ----------

    private JsonObject Sequences()
    {
        if (_sequences is not null) return _sequences;
        var path = Path.Combine(_directory, "_sequences.json");
        _sequences = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject() : new JsonObject();
        _sequences["ids"] ??= new JsonObject();
        _sequences["documents"] ??= new JsonObject();
        return _sequences;
    }

    /// <summary>Další volné Id tabulky (obdoba serial v PostgreSQL).</summary>
    public int NextId(string table)
    {
        var ids = Sequences()["ids"]!.AsObject();
        var last = Math.Max((int?)ids[table] ?? 0, Load(table).Select(r => r.Id).DefaultIfEmpty(0).Max());
        ids[table] = last + 1;
        _sequencesDirty = true;
        return last + 1;
    }

    /// <summary>Číselná řada dokladů (OBJ, PR) pro daný rok.</summary>
    public int NextDocument(string name, int year)
    {
        var docs = Sequences()["documents"]!.AsObject();
        var key = $"{name}-{year}";
        var next = ((int?)docs[key] ?? 0) + 1;
        docs[key] = next;
        _sequencesDirty = true;
        return next;
    }

    /// <summary>Atomický zápis změněných souborů (temp → rename).</summary>
    public void Save()
    {
        foreach (var table in _dirty)
            WriteAtomic(table + ".json", JsonSerializer.Serialize(_tables[table].Cast<object>().ToList(), Options));
        if (_sequencesDirty) WriteAtomic("_sequences.json", _sequences!.ToJsonString(Options));
        _dirty.Clear();
        _sequencesDirty = false;
    }

    private void WriteAtomic(string file, string content)
    {
        var path = Path.Combine(_directory, file);
        var temp = path + ".tmp";
        File.WriteAllText(temp, content);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Smaže všechna data (obnova demo dat).</summary>
    public static void Clear(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var f in Directory.GetFiles(directory, "*.json")) File.Delete(f);
    }
}
