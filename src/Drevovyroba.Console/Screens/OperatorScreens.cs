using Drevovyroba.ConsoleApp.Commands;
using Drevovyroba.ConsoleApp.UI;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;

namespace Drevovyroba.ConsoleApp.Screens;

/// <summary>Menu operátora strojů – UC-12, 13, 14, 15, 23.</summary>
public sealed class OperatorScreens(Session s)
{
    private Domain.Services.ProductionService P => s.App.Production;

    public void Run()
    {
        if (s.Machine is null && !SelectMachine()) return;
        while (true)
        {
            Ui.Screen($"MENU OPERÁTORA – stroj {s.Machine!.Code} {s.Machine.Name}");
            Console.WriteLine(" 1  Fronta výroby                      [UC-12]");
            Console.WriteLine(" 2  Zahájit výrobu                     [UC-13]");
            Console.WriteLine(" 3  Probíhající výroba (F5 / F8)       [UC-14, UC-15]");
            Console.WriteLine(" 4  Obnovit provoz stroje              [UC-23]");
            Console.WriteLine(" 5  Změnit stroj");
            Console.WriteLine(" 0  " + (s.User.IsOwner ? "Zpět do menu vlastníka" : "Odhlásit"));
            switch (Ui.ReadChoice())
            {
                case "1": Queue(); Ui.Pause(); break;
                case "2": Start(); Ui.Pause(); break;
                case "3": Active(); break;
                case "4": Ui.Try(() => s.Exec.Run(new RepairMachineCommand(P, s.User, s.Machine.Id))); Refresh(); Ui.Pause(); break;
                case "5": SelectMachine(); break;
                case "0" or "ESC": s.Machine = null; return;
            }
        }
    }

    public bool SelectMachine()
    {
        Ui.Screen("VÝBĚR STROJE");
        var machines = P.GetMachines(s.User);
        Ui.Table(["#", "Stroj", "Typ výroby", "Výkon", "Stav"],
            machines.Select(m => (IReadOnlyList<string>)[m.Id.ToString(), $"{m.Code} {m.Name}", m.TypeText, $"{m.CapacityKgPerHour:N0} kg/h", m.StatusText]));
        var id = Ui.ReadInt("Číslo stroje (0 = zpět)", 0, machines.Max(m => m.Id));
        if (id == 0) return s.Machine is not null;
        s.Machine = machines.FirstOrDefault(m => m.Id == id) ?? s.Machine;
        return s.Machine is not null;
    }

    private void Refresh() => s.Machine = P.GetMachines(s.User).First(m => m.Id == s.Machine!.Id);

    private IReadOnlyList<ProductionTaskDto> Queue()
    {
        Ui.Screen($"FRONTA VÝROBY – {s.Machine!.TypeText} [UC-12]");
        var q = P.GetQueue(s.User, s.Machine.Id);
        Ui.Table(["#", "Úkol", "Výrobek", "Množství", "Priorita", "Stav", "Objednávka", "Suroviny"],
            q.Select(t => (IReadOnlyList<string>)[t.Id.ToString(), t.Number, t.ProductName, Ui.Kg(t.PlannedKg), t.Priority, t.StatusText,
                (t.OrderNumber ?? "sklad") + (t.OrderAtRisk ? " (!)" : ""), t.RawMaterials]));
        return q;
    }

    private void Start()
    {
        var q = Queue().Where(t => t.Status == "VeFronte").ToList();
        if (q.Count == 0) return;
        var id = Ui.ReadInt("Číslo úkolu k zahájení (0 = zpět)", 0, int.MaxValue, q[0].Id);
        if (id == 0) return;
        s.Exec.Run(new StartProductionCommand(P, s.User, s.Machine!.Id, id));
        Refresh();
    }

    /// <summary>Detail probíhající výroby – F5 dokončit (UC-14), F8 porucha/zdržení (UC-15).</summary>
    private void Active()
    {
        while (true)
        {
            Ui.Screen($"PROBÍHAJÍCÍ VÝROBA – stroj {s.Machine!.Code} {s.Machine.Name} [UC-14 krok 1]");
            var t = P.GetActiveTask(s.User, s.Machine.Id);
            if (t is null) { Ui.Info("Na stroji neběží žádná výroba. Zahajte ji volbou 2."); Ui.Pause(); return; }
            Console.WriteLine($" Úkol:          {t.Number} ({t.StatusText}, priorita {t.Priority})");
            Console.WriteLine($" Výrobek:       {t.ProductName}");
            Console.WriteLine($" Objednávka:    {t.OrderNumber ?? "doplnění skladu"}{(t.OrderAtRisk ? "  – OHROŽENÁ" : "")}");
            Console.WriteLine($" Plán:          {Ui.Kg(t.PlannedKg)}   (suroviny rezervovány: {t.RawMaterials})");
            Console.WriteLine($" Operátor:      {t.OperatorName}");
            Console.WriteLine($" Zahájeno:      {t.StartedAt:d.M. HH:mm}    Odhad konce: {t.EstimatedEnd:d.M. HH:mm}");
            Console.WriteLine();
            Console.WriteLine(" [F5 / D] Dokončit výrobu   [F8 / P] Nahlásit poruchu / zdržení   [ESC / 0] Zpět");
            switch (Ui.ReadChoice())
            {
                case "F5" or "D": Finish(t); Ui.Pause(); break;
                case "F8" or "P": Fault(); Ui.Pause(); break;
                case "ESC" or "0": return;
            }
        }
    }

    private void Finish(ProductionTaskDto t)
    {
        if (t.Status != "Probiha") { Ui.Error("Výroba je pozastavená – nejprve obnovte provoz stroje."); return; }
        Ui.Info($"UC-14 krok 2: předvyplněno plánované množství {Ui.Kg(t.PlannedKg)}. Vyrobili jste méně? Přepište ho (alt. 3.2).");
        var kg = Ui.ReadDecimal("Skutečně vyrobené množství (kg)", 0.1m, t.PlannedKg, t.PlannedKg);
        s.Exec.Run(new FinishProductionCommand(P, s.User, s.Machine!.Id, kg));
        Refresh();
    }

    private void Fault()
    {
        Ui.Screen("NAHLÁŠENÍ PORUCHY / ZDRŽENÍ [UC-15 krok 2]");
        Console.WriteLine($" 1  {FaultType.FatalniPorucha.Text()}");
        Console.WriteLine($" 2  {FaultType.ZasekMaterialu.Text()}");
        Console.WriteLine($" 3  {FaultType.Jine.Text()}");
        Console.WriteLine(" 0  Zpět");
        var c = Ui.ReadChoice("Typ problému");
        ICommand? cmd = c switch
        {
            "1" => new ReportFaultCommand(P, s.User, s.Machine!.Id, FaultType.FatalniPorucha, null, Ui.ReadText("Popis poruchy")),
            "2" => new ReportFaultCommand(P, s.User, s.Machine!.Id, FaultType.ZasekMaterialu,
                Ui.ReadInt($"Počet minut zdržení (1–{Domain.Model.FaultLog.MaxJamMinutes})", 1, Domain.Model.FaultLog.MaxJamMinutes), null),
            "3" => new ReportFaultCommand(P, s.User, s.Machine!.Id, FaultType.Jine,
                Ui.ReadInt($"Počet minut zdržení (1–{Domain.Model.FaultLog.MaxJamMinutes})", 1, Domain.Model.FaultLog.MaxJamMinutes), Ui.ReadText("Popis", false)),
            _ => null
        };
        if (cmd is null) return;
        s.Exec.Run(cmd);
        Refresh();
    }
}
