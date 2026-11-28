using System.Collections.Concurrent;
using System.Globalization;
using Npgsql;
using NpgsqlTypes;

namespace Drevovyroba.Data.Sql;

/// <summary>Singleton – drží connection string a vytváří připojení k PostgreSQL.</summary>
public sealed class DbConnectionFactory
{
    private static DbConnectionFactory? _instance;
    private static readonly Lock _lock = new();

    public string ConnectionString { get; }
    private DbConnectionFactory(string connectionString) => ConnectionString = connectionString;

    public static DbConnectionFactory Initialize(string connectionString)
    {
        lock (_lock) return _instance = new DbConnectionFactory(connectionString);
    }

    public static DbConnectionFactory Instance => _instance ?? throw new InvalidOperationException("DbConnectionFactory není inicializována.");

    public NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(ConnectionString);
        c.Open();
        return c;
    }
}

/// <summary>Posledních N provedených SQL příkazů s parametry (pro menu Diagnostika).</summary>
public static class SqlCommandLog
{
    private static readonly ConcurrentQueue<string> _entries = new();
    private const int Capacity = 100;

    public static void Add(NpgsqlCommand cmd)
    {
        var ps = string.Join(", ", cmd.Parameters.Select(p => $"@{p.ParameterName}={Format(p.Value)}"));
        _entries.Enqueue($"{DateTime.Now:HH:mm:ss}  {cmd.CommandText.ReplaceLineEndings(" ")}" + (ps.Length > 0 ? $"   [{ps}]" : ""));
        while (_entries.Count > Capacity) _entries.TryDequeue(out _);
    }

    public static IReadOnlyList<string> Last(int count) => _entries.Reverse().Take(count).Reverse().ToList();

    private static string Format(object? v) => v switch
    {
        null or DBNull => "NULL",
        string s => $"'{(s.Length > 40 ? s[..40] + "…" : s)}'",
        string[] a => "{" + string.Join(",", a) + "}",
        int[] a => "{" + string.Join(",", a) + "}",
        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? ""
    };
}

/// <summary>Načtený řádek tabulky (sloupec → hodnota) s typovými přístupy.</summary>
public sealed class Row(Dictionary<string, object?> values)
{
    public object? this[string column] => values.TryGetValue(column, out var v) && v is not DBNull ? v : null;
    public int Int(string c) => Convert.ToInt32(this[c]);
    public int? IntN(string c) => this[c] is null ? null : Convert.ToInt32(this[c]);
    public decimal Dec(string c) => Convert.ToDecimal(this[c]);
    public decimal? DecN(string c) => this[c] is null ? null : Convert.ToDecimal(this[c]);
    public string Str(string c) => (this[c] as string)?.TrimEnd() ?? "";
    public string? StrN(string c) => (this[c] as string)?.TrimEnd();
    public bool Bool(string c) => (bool)this[c]!;
    public DateTime Time(string c) => (DateTime)this[c]!;
    public DateTime? TimeN(string c) => this[c] as DateTime?;
    public DateOnly Date(string c) => this[c] switch { DateOnly d => d, DateTime dt => DateOnly.FromDateTime(dt), _ => default };
    public DateOnly? DateN(string c) => this[c] is null ? null : Date(c);
    public T Enum<T>(string c) where T : struct, System.Enum => System.Enum.Parse<T>(Str(c));
}

/// <summary>Hodnota pro sloupec typu jsonb (Serialized LOB).</summary>
public sealed record JsonbValue(string? Json);

/// <summary>
/// Řádek k zápisu. Hodnota může být Func&lt;object?&gt; – cizí klíč na entitu, která dostane Id až při vložení.
/// </summary>
public sealed class TableRow(string table, Action<int>? setId = null)
{
    public string Table { get; } = table;
    public Dictionary<string, object?> Values { get; } = new();
    public Action<int>? SetId { get; } = setId;
    /// <summary>Id se nepřiděluje sekvencí, ale přebírá od předka (Class Table Inheritance).</summary>
    public bool IdFromParent { get; init; }
    /// <summary>Řádek se jen vkládá s novou entitou, při změnách se neporovnává (např. receptura).</summary>
    public bool InsertOnly { get; init; }

    public TableRow Set(string column, object? value) { Values[column] = value; return this; }

    public Dictionary<string, object?> Resolve() =>
        Values.ToDictionary(kv => kv.Key, kv => kv.Value is Func<object?> f ? f() : kv.Value);

    public int ResolvedId => Values.TryGetValue("id", out var v) ? Convert.ToInt32(v is Func<object?> f ? f() : v ?? 0) : 0;
}

internal static class SqlValue
{
    /// <summary>Převod hodnoty z domény na parametr Npgsql.</summary>
    public static NpgsqlParameter Param(string name, object? value) => value switch
    {
        null => new NpgsqlParameter(name, DBNull.Value),
        JsonbValue j => new NpgsqlParameter(name, NpgsqlDbType.Jsonb) { Value = (object?)j.Json ?? DBNull.Value },
        DateTime dt => new NpgsqlParameter(name, NpgsqlDbType.Timestamp) { Value = DateTime.SpecifyKind(dt, DateTimeKind.Unspecified) },
        Enum e => new NpgsqlParameter(name, e.ToString()),
        _ => new NpgsqlParameter(name, value)
    };

    public static string Text(object? v) => v switch
    {
        null => "NULL",
        JsonbValue j => j.Json ?? "NULL",
        DateTime dt => dt.ToString("d.M.yyyy HH:mm", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("d.M.yyyy", CultureInfo.InvariantCulture),
        decimal m => m.ToString("0.##", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? ""
    };

    public static bool Same(object? a, object? b) => a switch
    {
        null => b is null,
        JsonbValue ja => b is JsonbValue jb && NormalizeJson(ja.Json) == NormalizeJson(jb.Json),
        DateTime da => b is DateTime db && Math.Abs((da - db).TotalMilliseconds) < 1,
        decimal ma => b is not null && ma == Convert.ToDecimal(b),
        _ => Equals(a, b)
    };

    private static string? NormalizeJson(string? json) =>
        json is null ? null : System.Text.Json.Nodes.JsonNode.Parse(json)?.ToJsonString();
}
