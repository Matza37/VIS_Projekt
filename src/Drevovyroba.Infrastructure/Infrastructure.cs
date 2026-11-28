using Drevovyroba.Domain.External;

namespace Drevovyroba.Infrastructure;

/// <summary>Systémový čas s možností nastavit simulovaný čas (posun) – menu Diagnostika.</summary>
public sealed class SimulatedClock : IClock
{
    private TimeSpan _offset = TimeSpan.Zero;
    public DateTime Now => DateTime.Now + _offset;
    public bool IsSimulated => _offset != TimeSpan.Zero;

    public void Set(DateTime simulatedNow) => _offset = simulatedNow - DateTime.Now;
    public void Reset() => _offset = TimeSpan.Zero;
}

/// <summary>Technický log do souboru logs/app-RRRRMMDD.log (bez omezení uchování).</summary>
public sealed class AppLogger(string directory) : IAppLogger
{
    private static readonly Lock _lock = new();
    public string Directory { get; } = directory;

    public string CurrentFile => Path.Combine(Directory, $"app-{DateTime.Now:yyyyMMdd}.log");

    public void Info(string operation, string message) => Write($"[INFO]  {operation}: {message}");
    public void Error(string operation, Exception ex) => Write($"[ERROR] {operation}: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}");

    private void Write(string line)
    {
        lock (_lock)
        {
            System.IO.Directory.CreateDirectory(Directory);
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    using var fs = new FileStream(CurrentFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    using var w = new StreamWriter(fs);
                    w.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}");
                    return;
                }
                catch (IOException) { Thread.Sleep(50); }
            }
        }
    }

    public IReadOnlyList<string> Tail(int count)
    {
        if (!File.Exists(CurrentFile)) return [];
        using var fs = new FileStream(CurrentFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var r = new StreamReader(fs);
        var lines = r.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        return lines.TakeLast(count).ToList();
    }
}
