using System.Text.Json.Nodes;

namespace Drevovyroba.Infrastructure.Configuration;

public enum StorageKind { Sql, Json }

/// <summary>
/// Singleton – konfigurace aplikace ze sdíleného souboru appsettings.json v kořeni repozitáře.
/// Parametry příkazové řádky (--storage json, --external gateway) mají přednost.
/// </summary>
public sealed class AppConfig
{
    private static AppConfig? _instance;
    public static AppConfig Instance => _instance ?? throw new InvalidOperationException("Konfigurace není načtená.");

    public string RootDirectory { get; }
    public StorageKind Storage { get; private set; } = StorageKind.Sql;
    public string ConnectionString { get; private set; } = "Host=localhost;Port=5432;Database=drevovyroba;Username=drevovyroba;Password=drevovyroba";
    public string JsonDataPath { get; private set; } = "data/json";
    public string LogPath { get; private set; } = "logs";
    public string ExternalServices { get; private set; } = "Stub";
    public int TimeActorIntervalMinutes { get; private set; } = 60;
    public bool ResetData { get; private set; }

    private AppConfig(string root) => RootDirectory = root;

    public static AppConfig Load(string[] args)
    {
        var root = FindRoot();
        var cfg = new AppConfig(root);
        var file = Path.Combine(root, "appsettings.json");
        if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject json)
        {
            if ((string?)json["Storage"] is { } s) cfg.Storage = ParseStorage(s);
            if ((string?)json["ConnectionStrings"]?["Postgres"] is { } cs) cfg.ConnectionString = cs;
            if ((string?)json["JsonDataPath"] is { } jp) cfg.JsonDataPath = jp;
            if ((string?)json["LogPath"] is { } lp) cfg.LogPath = lp;
            if ((string?)json["ExternalServices"] is { } ex) cfg.ExternalServices = ex;
            if (json["TimeActorIntervalMinutes"] is { } ti) cfg.TimeActorIntervalMinutes = (int)ti;
        }

        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i].ToLowerInvariant();
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            if (a.StartsWith("--storage=")) cfg.Storage = ParseStorage(a["--storage=".Length..]);
            else if (a == "--storage" && Next() is { } s) cfg.Storage = ParseStorage(s);
            else if (a.StartsWith("--external=")) cfg.ExternalServices = a["--external=".Length..];
            else if (a == "--external" && Next() is { } e) cfg.ExternalServices = e;
            else if (a == "--reset") cfg.ResetData = true;
            else if (a == "--data" && Next() is { } d) cfg.JsonDataPath = d;
            else if (a == "--logs" && Next() is { } l) cfg.LogPath = l;
            else if (a == "--connection" && Next() is { } c) cfg.ConnectionString = c;
        }
        return _instance = cfg;
    }

    public string Resolve(string path) => Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(RootDirectory, path));
    public string JsonDirectory => Resolve(JsonDataPath);
    public string LogDirectory => Resolve(LogPath);

    private static StorageKind ParseStorage(string s) =>
        s.Trim().Equals("json", StringComparison.OrdinalIgnoreCase) ? StorageKind.Json : StorageKind.Sql;

    /// <summary>Kořen repozitáře (složka s Drevovyroba.slnx, v publikované verzi drevovyroba.root) – web i konzole tak sdílí data/json a logs.</summary>
    private static string FindRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "Drevovyroba.slnx")) || File.Exists(Path.Combine(dir.FullName, "drevovyroba.root")))
                    return dir.FullName;
        return AppContext.BaseDirectory; // publikovaná verze: vše vedle .exe
    }
}
