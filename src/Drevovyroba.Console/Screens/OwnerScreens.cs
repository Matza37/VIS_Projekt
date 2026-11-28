using Drevovyroba.ConsoleApp.Commands;
using Drevovyroba.ConsoleApp.UI;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Domain.Scheduling;
using Drevovyroba.Infrastructure;

namespace Drevovyroba.ConsoleApp.Screens;

/// <summary>Menu vlastníka – UC-05, 06, 08, 09, 11, 20, 21, 23, 24 + diagnostika + přístup k menu operátora a řidiče.</summary>
public sealed class OwnerScreens(Session s)
{
    private AppServices A => s.App;
    private DateOnly Today => DateOnly.FromDateTime(A.Clock.Now);

    public void Run()
    {
        while (true)
        {
            var unread = A.Notifications.CountUnread(s.User);
            Ui.Screen("MENU VLASTNÍKA");
            Console.WriteLine($" 1  {$"Notifikace ({unread} nepřečtených)",-39}[UC-24]");
            Console.WriteLine(" 2  Sklad – přehled a korekce               [UC-05]");
            Console.WriteLine(" 3  Objednávky (+ telefonická objednávka)   [UC-06, UC-01]");
            Console.WriteLine(" 4  Požadavky na suroviny                   [UC-08]");
            Console.WriteLine(" 5  Plán jízd                               [UC-09]");
            Console.WriteLine(" 6  Výroba – fronta, priorita, stroje       [UC-11, UC-23]");
            Console.WriteLine(" 7  Aktor Čas – kontrola minim / přepočet   [UC-20, UC-21]");
            Console.WriteLine(" 8  Diagnostika a ukázka vzorů");
            Console.WriteLine(" 9  Menu operátora (výběr stroje)");
            Console.WriteLine(" R  Menu řidiče (výběr řidiče)");
            Console.WriteLine(" 0  Odhlásit");
            switch (Ui.ReadChoice())
            {
                case "1": Notifications(); break;
                case "2": Stock(); break;
                case "3": Orders(); break;
                case "4": Supply(); break;
                case "5": Routes(); break;
                case "6": Production(); break;
                case "7": TimeActor(); break;
                case "8": new DiagnosticsScreens(s).Run(); break;
                case "9": new OperatorScreens(s).Run(); break;
                case "R": Driver(); break;
                case "0" or "ESC": return;
            }
        }
    }

    private void Notifications()
    {
        Ui.Screen("NOTIFIKACE [UC-24]");
        var list = A.Notifications.GetNotifications(s.User, false).Take(20).ToList();
        foreach (var n in list)
        {
            var color = n.Severity switch { "Critical" => ConsoleColor.Red, "Warning" => ConsoleColor.Yellow, _ => ConsoleColor.Gray };
            Ui.Color(color, $" {(n.Read ? " " : "●")} {n.CreatedAt:d.M. HH:mm}  [{n.Severity}] {n.Text}");
        }
        if (list.Count == 0) Console.WriteLine(" (žádné notifikace)");
        Console.WriteLine();
        if (list.Any(n => !n.Read) && Ui.Confirm("Označit vše jako přečtené?"))
            Ui.Result(A.Notifications.MarkRead(s.User, null));
        Ui.Pause();
    }

    private void Stock()
    {
        Ui.Screen("STAV SKLADU [UC-05]");
        var rows = A.Inventory.GetStockOverview(s.User);
        Ui.Table(["#", "Druh", "Název", "Sklad", "Rezervováno", "Volné", "Očekáváno", "Minimum", ""],
            rows.Select(r => (IReadOnlyList<string>)[r.Id.ToString(), r.Kind, r.Name, Ui.Kg(r.StockKg), Ui.Kg(r.ReservedKg), Ui.Kg(r.AvailableKg),
                Ui.Kg(r.ExpectedKg), Ui.Kg(r.MinStockKg), r.BelowMinimum ? "POD MINIMEM" : ""]));
        Console.WriteLine("\n Očekáváno = výrobky ve frontě výroby / suroviny v potvrzených a naložených požadavcích.");
        Console.WriteLine();
        Console.WriteLine(" K  Ruční korekce skladu   0  Zpět");
        if (Ui.ReadChoice() != "K") return;
        var kind = Ui.ReadText("Druh (V = výrobek, S = surovina)").ToUpperInvariant() == "S" ? "Surovina" : "Výrobek";
        var id = Ui.ReadInt("Číslo položky", 1, int.MaxValue);
        var kg = Ui.ReadDecimal("Nový stav skladu (kg)", 0, 1_000_000);
        var reason = Ui.ReadText("Důvod korekce");
        s.Exec.Run(new DelegateCommand("AdjustStock", () => A.Inventory.AdjustStock(s.User, kind, id, kg, reason)));
        Ui.Pause();
    }

    // ---------------- UC-06 ----------------

    private void Orders()
    {
        while (true)
        {
            Ui.Screen("OBJEDNÁVKY [UC-06]");
            var list = A.Orders.ListOrders(s.User, includeClosed: false);
            Ui.Table(["#", "Číslo", "Vytvořeno", "Zákazník", "Stav", "Termín", "Hmotnost", "Cena"],
                list.Select(o => (IReadOnlyList<string>)[o.Id.ToString(), o.Number, o.CreatedAt.ToString("d.M. HH:mm"), o.CustomerName,
                    o.StatusText + (o.AtRisk ? " (ohrožená)" : ""), o.EstimatedDelivery.ToString("d.M.yyyy"), Ui.Kg(o.WeightKg), Ui.Czk(o.TotalPrice)]));
            Console.WriteLine();
            Console.WriteLine(" D  Detail   Z  Zrušit objednávku   N  Nová telefonická objednávka (UC-01)   0  Zpět");
            switch (Ui.ReadChoice())
            {
                case "D": Ui.Try(() => OrderDetail(Ui.ReadInt("Číslo (#) objednávky", 1, int.MaxValue))); Ui.Pause(); break;
                case "Z":
                    var id = Ui.ReadInt("Číslo (#) objednávky ke zrušení", 1, int.MaxValue);
                    if (Ui.Confirm("Opravdu zrušit? Uvolní se rezervace a zruší úkoly výroby ve frontě."))
                        s.Exec.Run(new DelegateCommand($"CancelOrder({id})", () => A.Orders.CancelOrder(s.User, id)));
                    Ui.Pause();
                    break;
                case "N": Ui.Try(PhoneOrder); Ui.Pause(); break;
                case "0" or "ESC": return;
            }
        }
    }

    private void OrderDetail(int id)
    {
        var d = A.Orders.GetOrderDetail(s.User, id);
        Ui.Screen($"OBJEDNÁVKA {d.Summary.Number}");
        Console.WriteLine($" Zákazník: {d.Summary.CustomerName}   Tel.: {d.ContactPhone}");
        Console.WriteLine($" Adresa:   {d.DeliveryAddress} ({d.DistanceKm:N0} km)");
        Console.WriteLine($" Stav:     {d.Summary.StatusText}{(d.Summary.AtRisk ? " – OHROŽENÁ" : "")}   Termín: {d.DeliveryText}");
        Console.WriteLine();
        Ui.Table(["Výrobek", "Množství", "Cena/j.", "Celkem", "Hmotnost", "Konfigurace"],
            d.Items.Select(i => (IReadOnlyList<string>)[i.ProductName, $"{i.Quantity}× {i.SaleUnit}", Ui.Czk(i.UnitPrice), Ui.Czk(i.Subtotal), Ui.Kg(i.WeightKg), i.Configuration ?? ""]));
        Console.WriteLine($"\n Zboží {Ui.Czk(d.GoodsPrice)}  − sleva {Ui.Czk(d.Discount)}  + doprava {Ui.Czk(d.ShippingPrice)}  = {Ui.Czk(d.Summary.TotalPrice)}");
        if (d.ProductionInfo.Count > 0) { Console.WriteLine("\n Výroba:"); foreach (var p in d.ProductionInfo) Console.WriteLine("  " + p); }
        if (d.Messages.Count > 0) { Console.WriteLine("\n Zprávy zákazníkovi:"); foreach (var m in d.Messages) Console.WriteLine($"  {m.SentAt:d.M. HH:mm} [{m.Channel}] {m.Text}"); }
    }

    /// <summary>UC-06 → UC-01 přes konzoli: stejná BL jako web (ukázka nezávislosti BL na UI).</summary>
    private void PhoneOrder()
    {
        Ui.Screen("NOVÁ TELEFONICKÁ OBJEDNÁVKA [UC-06 → UC-01]");
        var customers = A.Customers.ListCustomers(s.User);
        Ui.Table(["#", "Zákazník", "E-mail", "Telefon", "Adresa", "Účet"],
            customers.Select(c => (IReadOnlyList<string>)[c.Id.ToString(), c.Name, c.Email, c.Phone ?? "", c.Address ?? "", c.Registered ? "ano" : "ne"]));
        var cid = Ui.ReadInt("Číslo zákazníka (0 = nový neregistrovaný)", 0, int.MaxValue);
        CustomerDto customer;
        if (cid == 0)
            customer = A.Customers.FindOrCreateUnregistered(s.User, Ui.ReadText("Jméno"), Ui.ReadText("Příjmení"), Ui.ReadText("E-mail"),
                Ui.ReadText("Telefon"), Ui.ReadText("Ulice a č. p."), Ui.ReadText("Obec"), Ui.ReadText("PSČ"));
        else customer = customers.FirstOrDefault(c => c.Id == cid) ?? throw new DomainException("Zákazník nenalezen.");

        var products = A.Catalog.GetProducts(new ProductFilter());
        Console.WriteLine();
        Ui.Table(["#", "Výrobek", "Jednotka", "Cena", "Skladem"],
            products.Select(p => (IReadOnlyList<string>)[p.Id.ToString(), p.Name, p.SaleUnit, Ui.Czk(p.Price), $"{p.AvailableUnits} j."]));
        var items = new List<QuoteItemDto>();
        while (true)
        {
            var pid = Ui.ReadInt("Číslo výrobku (0 = konec výběru)", 0, products.Max(p => p.Id));
            if (pid == 0) break;
            var qty = Ui.ReadInt("Počet prodejních jednotek", 1, 2000);
            var p = products.First(x => x.Id == pid);
            items.Add(p.Type == "Logs" ? new QuoteItemDto(pid, qty, Ui.ReadInt("Délka polen (25/33/50 cm)", 25, 50, 33), 15) : new QuoteItemDto(pid, qty));
        }
        if (items.Count == 0) return;

        var profile = customer.Address?.Split(", ");
        var street = Ui.ReadText("Ulice dodání", true, profile?[0]);
        var cityZip = profile is { Length: > 1 } ? profile[1].Split(' ', 3) : null;
        var zip = Ui.ReadText("PSČ dodání", true, cityZip is { Length: 3 } ? cityZip[0] + cityZip[1] : null);
        var city = Ui.ReadText("Obec dodání", true, cityZip is { Length: 3 } ? cityZip[2] : null);
        var phone = Ui.ReadText("Telefon", true, customer.Phone);

        var quote = A.Orders.CreateQuote(s.User, new QuoteRequestDto(items, street, city, zip, phone, "Telefonická objednávka", customer.Id));
        PrintQuote(quote);
        if (!Ui.Confirm("Zákazník termín přijímá – potvrdit závaznou objednávku?")) { Ui.Info("Objednávka zrušena, nic se neuložilo (alt. 3.5a)."); return; }
        var placed = A.Orders.PlaceOrder(s.User, new PlaceOrderDto(quote.QuoteId));
        Ui.Result(new OperationResult($"Objednávka {placed.Number} uložena ve stavu „{placed.StatusText}“, termín {placed.EstimatedDelivery:d.M.yyyy}.",
            placed.Changes, placed.Notes));
    }

    public static void PrintQuote(OrderQuoteDto q)
    {
        Console.WriteLine();
        Ui.Color(q.Scenario switch { "InStock" => ConsoleColor.Green, "ProductionNeeded" => ConsoleColor.Yellow, _ => ConsoleColor.Red },
            $" ■ {q.ScenarioText}: {q.Reason}");
        Ui.Table(["Výrobek", "Množství", "Cena", "Hmotnost", "Dostupnost"],
            q.Lines.Select(l => (IReadOnlyList<string>)[l.ProductName, $"{l.Quantity}× {l.SaleUnit}", Ui.Czk(l.Subtotal), Ui.Kg(l.WeightKg), l.Availability]));
        foreach (var n in q.Notes) Ui.Color(ConsoleColor.Yellow, " " + n);
        Console.WriteLine($" Vzdálenost {q.DistanceKm:N1} km ({q.DistanceSource}), zboží {Ui.Czk(q.GoodsPrice)}, sleva {Ui.Czk(q.Discount)} ({q.DiscountName}), doprava {Ui.Czk(q.ShippingPrice)}");
        Ui.Color(ConsoleColor.White, $" CELKEM {Ui.Czk(q.TotalPrice)}   TERMÍN DODÁNÍ {Ui.Date(q.EstimatedDelivery)}");
    }

    // ---------------- UC-08 ----------------

    private void Supply()
    {
        while (true)
        {
            Ui.Screen("POŽADAVKY NA SUROVINY [UC-08]");
            var list = A.Supply.GetRequests(s.User, onlyOpen: true);
            Ui.Table(["#", "Vytvořeno", "Dodavatel", "Stav", "Položky"],
                list.Select(r => (IReadOnlyList<string>)[r.Id.ToString(), r.CreatedAt.ToString("d.M. HH:mm"), r.Supplier, r.StatusText, r.Items]));
            Console.WriteLine("\n P  Potvrdit návrh (→ vyzvednutí při generování plánu jízd)   Z  Zrušit   0  Zpět");
            switch (Ui.ReadChoice())
            {
                case "P": { var id = Ui.ReadInt("Číslo požadavku", 1, int.MaxValue); s.Exec.Run(new DelegateCommand($"ConfirmSupply({id})", () => A.Supply.ConfirmRequest(s.User, id))); Ui.Pause(); break; }
                case "Z": { var id = Ui.ReadInt("Číslo požadavku", 1, int.MaxValue); s.Exec.Run(new DelegateCommand($"CancelSupply({id})", () => A.Supply.CancelRequest(s.User, id))); Ui.Pause(); break; }
                case "0" or "ESC": return;
            }
        }
    }

    // ---------------- UC-09 ----------------

    private void Routes()
    {
        var date = Today;
        while (true)
        {
            Ui.Screen($"PLÁN JÍZD – {Ui.Date(date)} [UC-09]");
            var plans = A.Logistics.GetPlans(s.User, date);
            if (plans.Count == 0) Console.WriteLine(" Na tento den není žádný plán.");
            foreach (var r in plans) { DriverScreens.PrintRoute(r); Console.WriteLine(); }
            Console.WriteLine(" G  Vygenerovat / doplnit plán   D  Jiné datum   Z  Zítra (další prac. den)   0  Zpět");
            switch (Ui.ReadChoice())
            {
                case "G": s.Exec.Run(new DelegateCommand($"GeneratePlan({date:d.M.yyyy})", () => A.Logistics.GeneratePlan(s.User, date))); Ui.Pause(); break;
                case "D":
                    if (DateOnly.TryParseExact(Ui.ReadText("Datum (d.M.yyyy)"), "d.M.yyyy", out var d)) date = d; else Ui.Error("Neplatné datum.");
                    break;
                case "Z": date = WorkCalendar.NextWorkingDay(Today); break;
                case "0" or "ESC": return;
            }
        }
    }

    // ---------------- Výroba ----------------

    private void Production()
    {
        while (true)
        {
            Ui.Screen("VÝROBA – PŘEHLED");
            var machines = A.Production.GetMachines(s.User);
            Ui.Table(["#", "Stroj", "Typ", "Výkon", "Stav"],
                machines.Select(m => (IReadOnlyList<string>)[m.Id.ToString(), $"{m.Code} {m.Name}", m.TypeText, $"{m.CapacityKgPerHour:N0} kg/h", m.StatusText]));
            Console.WriteLine();
            var q = A.Production.GetQueue(s.User, null);
            Ui.Table(["#", "Úkol", "Výrobek", "Množství", "Priorita", "Stav", "Stroj", "Objednávka"],
                q.Select(t => (IReadOnlyList<string>)[t.Id.ToString(), t.Number, t.ProductName, Ui.Kg(t.PlannedKg), t.Priority, t.StatusText, t.Machine ?? "", t.OrderNumber ?? "sklad"]));
            Console.WriteLine("\n P  Mimořádná priorita [UC-11]   O  Obnovit provoz stroje [UC-23]   0  Zpět");
            switch (Ui.ReadChoice())
            {
                case "P":
                    var id = Ui.ReadInt("Číslo úkolu", 1, int.MaxValue);
                    var high = Ui.Confirm("Nastavit vysokou prioritu? (n = normální)");
                    s.Exec.Run(new DelegateCommand($"SetPriority({id})", () => A.Production.SetPriority(s.User, id, high ? Priority.Vysoka : Priority.Normalni)));
                    Ui.Pause();
                    break;
                case "O":
                    var mid = Ui.ReadInt("Číslo stroje", 1, int.MaxValue);
                    s.Exec.Run(new RepairMachineCommand(A.Production, s.User, mid));
                    Ui.Pause();
                    break;
                case "0" or "ESC": return;
            }
        }
    }

    private void TimeActor()
    {
        Ui.Screen("AKTOR ČAS – RUČNÍ SPUŠTĚNÍ");
        Console.WriteLine(" 1  Kontrola minimálních zásob      [UC-20]");
        Console.WriteLine(" 2  Přepočet zpožděných objednávek  [UC-21]");
        Console.WriteLine(" 0  Zpět");
        switch (Ui.ReadChoice())
        {
            case "1": s.Exec.Run(new DelegateCommand("MinimumStockCheck", () => A.Inventory.RunMinimumStockCheck(s.User))); Ui.Pause(); break;
            case "2": s.Exec.Run(new DelegateCommand("RecalculateDelayedOrders", () => A.Logistics.RecalculateDelayedOrders(s.User))); Ui.Pause(); break;
        }
    }

    private void Driver()
    {
        Ui.Screen("VÝBĚR ŘIDIČE");
        var drivers = A.Auth.GetEmployees(s.User).Where(e => e.Role == Role.Driver.Text()).ToList();
        Ui.Table(["#", "Login", "Jméno"], drivers.Select(d => (IReadOnlyList<string>)[d.Id.ToString(), d.Login, d.Name]));
        var id = Ui.ReadInt("Číslo řidiče (0 = zpět)", 0, int.MaxValue);
        var drv = drivers.FirstOrDefault(d => d.Id == id);
        if (drv is not null) new DriverScreens(s, drv.Id, drv.Name).Run();
    }
}
