using Drevovyroba.ConsoleApp.Commands;
using Drevovyroba.ConsoleApp.UI;
using Drevovyroba.Infrastructure;

namespace Drevovyroba.ConsoleApp.Screens;

/// <summary>Diagnostika – ukázka vzorů „na jedno kliknutí“ pro obhajobu.</summary>
public sealed class DiagnosticsScreens(Session s)
{
    private DiagnosticsService D => s.App.Diagnostics;

    public void Run()
    {
        while (true)
        {
            Ui.Screen("DIAGNOSTIKA A UKÁZKA VZORŮ");
            foreach (var line in D.GetInfo(s.User)) Console.WriteLine(" " + line);
            Console.WriteLine();
            Console.WriteLine(" 1  Nastavit simulovaný čas          2  Přepnout STUB / GATEWAY");
            Console.WriteLine(" 3  Posledních 20 SQL příkazů        4  Ukázka Identity Map a Lazy Load");
            Console.WriteLine(" 5  Audit (filtr podle entity)       6  Technický log");
            Console.WriteLine(" 7  Odeslané zprávy zákazníkům       8  Historie příkazů konzole (Command)");
            Console.WriteLine(" 9  Mapa vzorů → třídy               X  Obnovit demo data (smaže vše!)");
            Console.WriteLine(" 0  Zpět");
            switch (Ui.ReadChoice())
            {
                case "1": SetClock(); break;
                case "2": Ui.Success($"Externí služby: {D.ToggleExternalMode(s.User)}"); Ui.Pause(); break;
                case "3": Print("POSLEDNÍ SQL PŘÍKAZY (parametrizované)", D.GetCommandLog(s.User, 20)); break;
                case "4": Print("IDENTITY MAP A LAZY LOAD", D.IdentityMapDemo(s.User)); break;
                case "5": Audit(); break;
                case "6": Print("TECHNICKÝ LOG", D.GetTechLog(s.User, 25)); break;
                case "7": Print("ODESLANÉ ZPRÁVY (SMS/E-mail brána)", D.GetSentMessages(s.User)); break;
                case "8": Print("HISTORIE PŘÍKAZŮ", CommandExecutor.History.TakeLast(20)
                    .Select(h => $"{h.Time:HH:mm:ss} {h.User,-10} {(h.Success ? "OK   " : "CHYBA")} {h.Command}: {h.Result}").ToList()); break;
                case "9": Print("MAPA VZORŮ", DiagnosticsService.PatternMap()); break;
                case "X":
                    if (Ui.Confirm("Opravdu smazat všechna data a obnovit demo data?")) { D.ResetDemoData(s.User); Ui.Success("Demo data obnovena."); }
                    Ui.Pause();
                    break;
                case "0" or "ESC": return;
            }
        }
    }

    private void SetClock()
    {
        var text = Ui.ReadText("Simulovaný čas (d.M.yyyy HH:mm, prázdné = skutečný čas)", false);
        if (text.Length == 0) { D.SetClock(s.User, null); Ui.Success("Používá se skutečný čas."); }
        else if (DateTime.TryParseExact(text, "d.M.yyyy HH:mm", Ui.Cz, System.Globalization.DateTimeStyles.None, out var t))
        {
            D.SetClock(s.User, t);
            Ui.Success($"Simulovaný čas nastaven na {t:d.M.yyyy HH:mm} (platí jen pro tuto konzoli).");
        }
        else Ui.Error("Neplatný formát.");
        Ui.Pause();
    }

    private void Audit()
    {
        var entity = Ui.ReadText("Entita (orders, production_tasks, route_tasks, …; prázdné = vše)", false);
        Print("AUDIT", s.App.Notifications.GetAudit(s.User, 25, entity)
            .Select(a => $"{a.Timestamp:d.M. HH:mm:ss} u{a.UserId?.ToString() ?? "-",-3} {a.Action,-20} {a.Entity} #{a.EntityId}: {a.OldValue} → {a.NewValue}").ToList());
    }

    private static void Print(string title, IReadOnlyList<string> lines)
    {
        Ui.Screen(title);
        foreach (var l in lines) Console.WriteLine(" " + l);
        if (lines.Count == 0) Console.WriteLine(" (prázdné)");
        Ui.Pause();
    }
}
