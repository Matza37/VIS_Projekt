using Drevovyroba.ConsoleApp.Commands;
using Drevovyroba.ConsoleApp.UI;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Domain.Model;

namespace Drevovyroba.ConsoleApp.Screens;

/// <summary>Menu řidiče – UC-16, 17, 18, 19, 22. Vlastník může zvolit libovolného řidiče.</summary>
public sealed class DriverScreens(Session s, int? driverId = null, string? driverName = null)
{
    private Domain.Services.LogisticsService L => s.App.Logistics;

    public void Run()
    {
        while (true)
        {
            Ui.Screen("MENU ŘIDIČE" + (driverName is null ? "" : $" – {driverName}"));
            Console.WriteLine(" 1  Dnešní plán jízd                      [UC-16]");
            Console.WriteLine(" 2  Zahájit trasu");
            Console.WriteLine(" 3  Detail úkolu (naložit / doručit / příjezd)  [UC-17, UC-18, UC-22]");
            Console.WriteLine(" 4  Nahlásit zpoždění                     [UC-19]");
            Console.WriteLine(" 0  " + (s.User.IsOwner ? "Zpět do menu vlastníka" : "Odhlásit"));
            switch (Ui.ReadChoice())
            {
                case "1": Plan(); Ui.Pause(); break;
                case "2": Ui.Try(() => s.Exec.Run(new StartRouteCommand(L, s.User, driverId))); Ui.Pause(); break;
                case "3": TaskDetail(); Ui.Pause(); break;
                case "4": Delay(); Ui.Pause(); break;
                case "0" or "ESC": return;
            }
        }
    }

    private RouteDto? Plan()
    {
        Ui.Screen("DNEŠNÍ PLÁN JÍZD [UC-16]");
        var r = L.GetDriverPlan(s.User, driverId);
        if (r is null) { Ui.Info("Na dnešek nemáte žádný plán jízd."); return null; }
        PrintRoute(r);
        return r;
    }

    public static void PrintRoute(RouteDto r)
    {
        Console.WriteLine($" Řidič: {r.DriverName}   Datum: {Ui.Date(r.Date)}   Stav trasy: {r.StatusText}   Náklad: {Ui.Kg(r.LoadKg)}");
        Console.WriteLine();
        Ui.Table(["#", "Pořadí", "Čas", "Typ", "Stav", "Popis", "km"],
            r.Tasks.Select(t => (IReadOnlyList<string>)[t.Id.ToString(), t.Sequence.ToString(), Ui.Time(t.PlannedTime), t.TypeName,
                t.StatusText + (t.PostponedTo is { } p ? $" na {p:d.M.}" : ""), t.Description, t.DistanceKm.ToString("N0")]));
    }

    private void TaskDetail()
    {
        var r = Plan();
        if (r is null) return;
        var id = Ui.ReadInt("Číslo úkolu (0 = zpět)", 0, int.MaxValue);
        if (id == 0) return;
        RouteTaskDto t;
        try { t = L.GetTask(s.User, id); }
        catch (Domain.Common.DomainException ex) { Ui.Error(ex.Message); return; }

        Ui.Screen($"DETAIL ÚKOLU #{t.Id} – {t.TypeName}");
        Console.WriteLine($" {t.Description}");
        Console.WriteLine($" Plánovaný čas: {Ui.Time(t.PlannedTime)}   Stav: {t.StatusText}   Telefon: {t.Phone}");
        Console.WriteLine();
        if (t.Kind == "P")
        {
            Ui.Table(["Surovina", "Objednáno", "Naloženo"],
                t.Lines.Select(l => (IReadOnlyList<string>)[l.RawMaterial, Ui.Kg(l.OrderedKg), l.LoadedKg is { } kg ? Ui.Kg(kg) : "–"]));
            Console.WriteLine();
            if (t.Status == "Planovano") Load(t);
            else if (t.Status == "NaCeste" && Ui.Confirm("UC-22: Potvrdit příjezd na sklad a naskladnit suroviny?"))
                s.Exec.Run(new ConfirmArrivalCommand(L, s.User, t.Id));
        }
        else if (t.Status == "NaCeste" && Ui.Confirm("UC-18: Potvrdit doručení objednávky zákazníkovi?"))
            s.Exec.Run(new ConfirmDeliveryCommand(L, s.User, t.Id));
        else Ui.Info("Pro tento úkol teď není žádná akce (rozvoz musí být „Na cestě“ – zahajte trasu).");
    }

    /// <summary>UC-17: potvrzení naloženého množství (předvyplněno objednané, lze přepsat – alt. 3.2).</summary>
    private void Load(RouteTaskDto t)
    {
        Ui.Info("UC-17 krok 3: zkontrolujte náklad. Dodavatel připravil méně? Přepište množství (alt. 3.2).");
        var loaded = new Dictionary<int, decimal>();
        foreach (var l in t.Lines)
            loaded[l.RawMaterialId] = Ui.ReadDecimal($"Naloženo {l.RawMaterial} (kg)", 0, l.OrderedKg, l.OrderedKg);
        s.Exec.Run(new ConfirmLoadingCommand(L, s.User, t.Id, loaded));
    }

    private void Delay()
    {
        Ui.Screen("NAHLÁŠENÍ ZPOŽDĚNÍ NA TRASE [UC-19]");
        var r = L.GetDriverPlan(s.User, driverId);
        if (r is null) { Ui.Info("Na dnešek nemáte žádný plán jízd."); return; }
        PrintRoute(r);
        Console.WriteLine();
        var min = Ui.ReadInt($"Odhad zdržení v minutách (1–{DailyRoute.MaxDelayMinutes}, 0 = zpět)", 0, DailyRoute.MaxDelayMinutes);
        if (min == 0) return;
        if (s.Exec.Run(new ReportDelayCommand(L, s.User, min, driverId)))
        {
            Console.WriteLine();
            var updated = L.GetDriverPlan(s.User, driverId);
            if (updated is not null) PrintRoute(updated);
        }
    }
}
