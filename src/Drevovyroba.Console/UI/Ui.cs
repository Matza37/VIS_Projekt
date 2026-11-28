using System.Globalization;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;

namespace Drevovyroba.ConsoleApp.UI;

/// <summary>Pomocné metody konzolového UI: hlavička, tabulky, barvy, bezpečné čtení vstupu.</summary>
public static class Ui
{
    public static readonly CultureInfo Cz = CultureInfo.GetCultureInfo("cs-CZ");
    private const int Width = 92;

    /// <summary>Funkce vracející text hlavičky (uživatel, úložiště, čas, stroj).</summary>
    public static Func<(string Left1, string Right1, string Left2, string Right2)>? HeaderProvider { get; set; }

    public static void Screen(string title)
    {
        try { if (!Console.IsOutputRedirected) Console.Clear(); } catch (IOException) { }
        var line = new string('=', Width);
        Console.ForegroundColor = ConsoleColor.DarkYellow;
        Console.WriteLine(line);
        if (HeaderProvider is not null)
        {
            var h = HeaderProvider();
            Console.WriteLine($" {h.Left1,-38}| {h.Right1}");
            Console.WriteLine($" {h.Left2,-38}| {h.Right2}");
        }
        else Console.WriteLine(" IS DŘEVOVÝROBA – KONZOLE");
        Console.WriteLine(line);
        Console.ResetColor();
        Console.ForegroundColor = ConsoleColor.White;
        Console.WriteLine($" {title}");
        Console.ResetColor();
        Console.WriteLine(new string('-', Width));
    }

    public static void Color(ConsoleColor c, string text)
    {
        Console.ForegroundColor = c;
        Console.WriteLine(text);
        Console.ResetColor();
    }

    public static void Success(string t) => Color(ConsoleColor.Green, "✔ " + t);
    public static void Warning(string t) => Color(ConsoleColor.Red, "! " + t);
    public static void Info(string t) => Color(ConsoleColor.Cyan, t);
    public static void Error(string t) => Color(ConsoleColor.Red, "✘ " + t);

    /// <summary>Výsledek akce + žlutý blok „Změny v úložišti“ (stav systému po ukončení UC).</summary>
    public static void Result(OperationResult r)
    {
        Success(r.Message);
        foreach (var w in r.Warnings) Color(ConsoleColor.Yellow, "  " + w);
        if (r.Changes.Count == 0) return;
        Color(ConsoleColor.Yellow, "Změny v úložišti:");
        foreach (var c in r.Changes) Color(ConsoleColor.Yellow, "  " + c);
    }

    public static void Table(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows)
    {
        var data = rows.ToList();
        var widths = headers.Select((h, i) => Math.Min(42, Math.Max(h.Length, data.Select(r => r[i].Length).DefaultIfEmpty(0).Max()))).ToArray();
        string Fmt(IReadOnlyList<string> cells) => " " + string.Join("  ", cells.Select((c, i) => Cut(c, widths[i]).PadRight(widths[i])));
        Console.ForegroundColor = ConsoleColor.Gray;
        Console.WriteLine(Fmt(headers));
        Console.WriteLine(" " + string.Join("  ", widths.Select(w => new string('─', w))));
        Console.ResetColor();
        if (data.Count == 0) Console.WriteLine(" (žádné záznamy)");
        foreach (var r in data) Console.WriteLine(Fmt(r));
    }

    private static string Cut(string s, int w) => s.Length <= w ? s : s[..(w - 1)] + "…";

    public static string Kg(decimal kg) => kg.ToString("N0", Cz) + " kg";
    public static string Czk(decimal v) => v.ToString("N0", Cz) + " Kč";
    public static string Time(DateTime? t) => t?.ToString("HH:mm") ?? "–";
    public static string Date(DateOnly d) => d.ToString("ddd d.M.yyyy", Cz);

    // ---------- vstup ----------

    public static string? ReadLine(string prompt)
    {
        Console.Write(prompt);
        return Console.ReadLine();
    }

    public static string ReadText(string prompt, bool required = true, string? defaultValue = null)
    {
        while (true)
        {
            var s = ReadLine(defaultValue is null ? $"{prompt}: " : $"{prompt} [{defaultValue}]: ")?.Trim();
            if (s is null) throw new EndOfStreamException();
            if (s.Length == 0 && defaultValue is not null) return defaultValue;
            if (s.Length > 0 || !required) return s;
            Error("Hodnota je povinná.");
        }
    }

    public static int ReadInt(string prompt, int min, int max, int? defaultValue = null)
    {
        while (true)
        {
            var s = ReadText(prompt, true, defaultValue?.ToString());
            if (int.TryParse(s, out var v) && v >= min && v <= max) return v;
            Error($"Zadejte celé číslo {min}–{max}.");
        }
    }

    public static decimal ReadDecimal(string prompt, decimal min, decimal max, decimal? defaultValue = null)
    {
        while (true)
        {
            var s = ReadText(prompt, true, defaultValue?.ToString("0.#", Cz))?.Replace(" ", "").Replace('.', ',');
            if (decimal.TryParse(s, NumberStyles.Number, Cz, out var v) && v >= min && v <= max) return v;
            Error($"Zadejte číslo {min.ToString("0.#", Cz)}–{max.ToString("0.#", Cz)}.");
        }
    }

    public static bool Confirm(string prompt)
    {
        var s = ReadText($"{prompt} (a/n)", true, "a").ToLowerInvariant();
        return s is "a" or "ano" or "y";
    }

    /// <summary>Volba v menu – číslice, písmeno nebo funkční klávesa (F5, F8, ESC).</summary>
    public static string ReadChoice(string prompt = "Volba")
    {
        Console.Write($"{prompt}: ");
        if (Console.IsInputRedirected)
        {
            var line = Console.ReadLine() ?? throw new EndOfStreamException();
            return line.Trim().ToUpperInvariant();
        }
        var key = Console.ReadKey(intercept: true);
        var choice = key.Key switch
        {
            ConsoleKey.F5 => "F5",
            ConsoleKey.F8 => "F8",
            ConsoleKey.Escape => "ESC",
            _ => key.KeyChar.ToString().ToUpperInvariant()
        };
        Console.WriteLine(choice);
        return choice;
    }

    public static void Pause()
    {
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.Write("\nPokračujte libovolnou klávesou…");
        Console.ResetColor();
        if (Console.IsInputRedirected) Console.ReadLine();
        else Console.ReadKey(true);
        Console.WriteLine();
    }

    /// <summary>Spustí akci a doménovou chybu zobrazí jako bezpečnou hlášku.</summary>
    public static void Try(Action action)
    {
        try { action(); }
        catch (DomainException ex) { Error(ex.Message); }
    }
}
