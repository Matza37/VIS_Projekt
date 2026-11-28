using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Domain.Security;
using Drevovyroba.Infrastructure;
using Drevovyroba.Infrastructure.Configuration;

namespace Drevovyroba.Tests;

/// <summary>
/// Integrační testy demo scénáře (kap. 16 návrhu) nad oběma úložišti.
/// SQL varianta běží jen, když je nastavena proměnná DREVOVYROBA_TEST_PG (connection string).
/// </summary>
public class ScenarioTests
{
    public static TheoryData<string> Storages()
    {
        var d = new TheoryData<string> { "json" };
        if (Environment.GetEnvironmentVariable("DREVOVYROBA_TEST_PG") is { Length: > 0 }) d.Add("sql");
        return d;
    }

    private static AppServices Create(string storage)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "drevovyroba-tests", Guid.NewGuid().ToString("N"));
        var args = new List<string> { "--storage", storage, "--data", Path.Combine(tmp, "json"), "--logs", Path.Combine(tmp, "logs"), "--reset" };
        if (storage == "sql") args.AddRange(["--connection", Environment.GetEnvironmentVariable("DREVOVYROBA_TEST_PG")!]);
        var app = new AppServices(AppConfig.Load([.. args]));
        app.EnsureData();
        return app;
    }

    private static QuoteRequestDto Quote(params QuoteItemDto[] items) => new(items, "Hlavní 12", "Ostrava", "70200", "777111222");

    [Theory, MemberData(nameof(Storages))]
    public void Full_demo_scenario(string storage)
    {
        var app = Create(storage);
        var novak = app.Auth.Login("novak@example.cz", "Heslo123!");
        var owner = app.Auth.Login("vlastnik", "Heslo123!");
        var op1 = app.Auth.Login("operator1", "Heslo123!");
        var drv1 = app.Auth.Login("ridic1", "Heslo123!");
        var drv2 = app.Auth.Login("ridic2", "Heslo123!");
        Assert.Throws<DomainException>(() => app.Auth.Login("vlastnik", "spatne"));

        var products = app.Catalog.GetProducts(new ProductFilter());
        int Pid(string name) => products.Single(p => p.Name == name).Id;
        Assert.Equal(6, products.Count);
        Assert.Single(app.Catalog.GetProducts(new ProductFilter(Material: "Dub", Type: "Logs")));

        // UC-01 hlavní: 2 prms buku – vše skladem
        var q1 = app.Orders.CreateQuote(novak, Quote(new QuoteItemDto(Pid("Polínka buk 33 cm"), 2, 33, 15, "Paleta")));
        Assert.Equal("InStock", q1.Scenario);
        Assert.Equal(300, q1.ShippingPrice);
        var placed1 = app.Orders.PlaceOrder(novak, new PlaceOrderDto(q1.QuoteId));
        Assert.Equal("Prijato", placed1.Status);
        Assert.Contains(placed1.Changes, c => c.StartsWith("orders #"));
        Assert.Contains(app.Orders.ListOrders(owner, false), o => o.Number == placed1.Number); // propojení web ↔ konzole

        // UC-01 alt B: 200 pytlů pelet – nutná výroba
        var q2 = app.Orders.CreateQuote(novak, Quote(new QuoteItemDto(Pid("Pelety smrk"), 200)));
        Assert.Equal("ProductionNeeded", q2.Scenario);
        Assert.Equal(1100, q2.Discount); // 3 000 kg > 2 000 kg → 5 %
        var placed2 = app.Orders.PlaceOrder(novak, new PlaceOrderDto(q2.QuoteId));
        Assert.Equal("VeVyrobe", placed2.Status);

        // UC-01 alt A: polínka dub – chybí výrobky i suroviny
        var q3 = app.Orders.CreateQuote(novak, Quote(new QuoteItemDto(Pid("Polínka dub 33 cm"), 1, 33, 15)));
        Assert.Equal("MaterialNeeded", q3.Scenario);
        Assert.True(q3.EstimatedDelivery > q2.EstimatedDelivery);
        var placed3 = app.Orders.PlaceOrder(novak, new PlaceOrderDto(q3.QuoteId));
        Assert.Equal("CekaNaMaterial", placed3.Status);
        Assert.Contains(app.Supply.GetRequests(owner, true), r => r.Status == "Navrh");
        Assert.NotEmpty(app.Notifications.GetNotifications(owner, true));

        // Bezpečnost: zákazník nevidí cizí objednávku, operátor nesmí do menu vlastníka
        var svoboda = app.Auth.Login("svoboda@example.cz", "Heslo123!");
        Assert.Throws<AuthorizationException>(() => app.Orders.GetOrderDetail(svoboda, placed1.OrderId));
        Assert.Throws<AuthorizationException>(() => app.Inventory.GetStockOverview(op1));

        // UC-14 alt: dokončení PR-001 na lisu #02 s menším množstvím → nový úkol
        var machines = app.Production.GetMachines(op1);
        var press = machines.Single(m => m.Name == "Briketovací lis");
        var active = app.Production.GetActiveTask(op1, press.Id)!;
        Assert.Equal(1000, active.PlannedKg);
        var fin = app.Production.FinishTask(op1, press.Id, 800);
        Assert.Contains(fin.Warnings, w => w.Contains("vysokou prioritou"));
        var queue = app.Production.GetQueue(op1, press.Id);
        Assert.Contains(queue, t => t.Priority == "Vysoká" && t.PlannedKg == 200);

        // UC-13 + UC-14 hlavní: zahájení a dokončení zbytku → objednávka připravena k závozu
        var remainder = queue.First(t => t.Priority == "Vysoká");
        app.Production.StartTask(op1, press.Id, remainder.Id);
        app.Production.FinishTask(op1, press.Id, 200);
        Assert.Equal("PripravenoKZavozu", app.Orders.GetOrderDetail(owner, 1).Summary.Status);

        // UC-15: zásek (alt) a fatální porucha (hlavní) na peletovací lince
        var pelletLine = machines.Single(m => m.Name == "Peletovací linka");
        var pelletTask = app.Production.GetQueue(op1, pelletLine.Id).First();
        app.Production.StartTask(op1, pelletLine.Id, pelletTask.Id);
        var jam = app.Production.ReportFault(op1, pelletLine.Id, FaultType.ZasekMaterialu, 15, null);
        Assert.Contains("15 min", jam.Message);
        app.Production.ReportFault(op1, pelletLine.Id, FaultType.FatalniPorucha, null, "Prasklé ložisko");
        Assert.True(app.Orders.GetOrderDetail(novak, placed2.OrderId).Summary.AtRisk);
        Assert.Contains(app.Notifications.GetNotifications(owner, true), n => n.Severity == "Critical");
        app.Production.RepairMachine(op1, pelletLine.Id);
        Assert.False(app.Orders.GetOrderDetail(novak, placed2.OrderId).Summary.AtRisk);

        // UC-17 alt: ridic1 naloží jen 500 kg dubu → varování + nový návrh
        app.Logistics.StartRoute(drv1);
        var pickup = app.Logistics.GetDriverPlan(drv1)!.Tasks.Single(t => t.Kind == "P");
        var dubId = pickup.Lines.Single().RawMaterialId;
        var loading = app.Logistics.ConfirmLoading(drv1, pickup.Id, new Dictionary<int, decimal> { [dubId] = 500 });
        Assert.Contains(loading.Warnings, w => w.Contains("Nedostatek"));

        // UC-22: příjezd → naskladnění
        var arrival = app.Logistics.ConfirmArrival(drv1, pickup.Id);
        Assert.Contains(arrival.Changes, c => c.Contains("raw_materials"));

        // UC-19 hlavní (20 min) a alternativa (60 min → přesun)
        app.Logistics.StartRoute(drv2);
        var d20 = app.Logistics.ReportDelay(drv2, 20);
        Assert.Empty(d20.Warnings);
        var d60 = app.Logistics.ReportDelay(drv2, 60);
        Assert.Contains(d60.Warnings, w => w.Contains("není možné"));
        var plan2 = app.Logistics.GetDriverPlan(drv2)!;
        Assert.Contains(plan2.Tasks, t => t.Status == "Presunuto");

        // UC-18: doručení první zastávky
        var first = plan2.Tasks.First(t => t.Status == "NaCeste");
        app.Logistics.ConfirmDelivery(drv2, first.Id);
        Assert.Contains(app.Orders.GetOrderDetail(owner, app.Orders.ListOrders(owner, true).Single(o => o.Number == first.OrderNumber).Id).Messages,
            m => m.Text.Contains("doručena"));

        // UC-09: plán jízd na zítřek (přesunutá objednávka + objednávka z UC-01)
        var tomorrow = Domain.Scheduling.WorkCalendar.NextWorkingDay(DateOnly.FromDateTime(app.Clock.Now));
        var gen = app.Logistics.GeneratePlan(owner, tomorrow);
        Assert.Contains("vygenerován", gen.Message);
        Assert.NotEmpty(app.Logistics.GetPlans(owner, tomorrow).SelectMany(r => r.Tasks));

        // UC-20 a UC-21
        var min = app.Inventory.RunMinimumStockCheck(owner);
        Assert.NotNull(min.Message);
        var recalc = app.Logistics.RecalculateDelayedOrders(owner);
        Assert.NotNull(recalc.Message);

        // UC-06 zrušení objednávky uvolní rezervaci
        var cancel = app.Orders.CancelOrder(owner, placed3.OrderId);
        Assert.Contains(cancel.Changes, c => c.Contains("Zruseno"));

        // Diagnostika: Identity Map
        var im = app.Diagnostics.IdentityMapDemo(owner);
        Assert.Contains("ReferenceEquals = True", im[0]);
    }

    [Theory, MemberData(nameof(Storages))]
    public void Registration_upgrades_unregistered_customer(string storage)
    {
        var app = Create(storage);
        var user = app.Auth.RegisterCustomer(new RegisterCustomerDto("Karel", "Dvořák", "dvorak@example.cz", "777555666", "Dlouhá 8", "Havířov", "73601", "NoveHeslo1"));
        Assert.Equal(Role.Customer, user.Role);
        Assert.Throws<DomainException>(() => app.Auth.RegisterCustomer(
            new RegisterCustomerDto("Karel", "Dvořák", "dvorak@example.cz", null, null, null, null, "NoveHeslo1")));
        Assert.Equal("Dvořák", app.Customers.GetProfile(app.Auth.Login("dvorak@example.cz", "NoveHeslo1")).LastName);
    }
}
