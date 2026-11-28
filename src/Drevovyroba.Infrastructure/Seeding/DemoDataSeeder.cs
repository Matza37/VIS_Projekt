using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.External;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;
using Drevovyroba.Domain.Scheduling;
using Drevovyroba.Domain.Security;
using Drevovyroba.Domain.Services;

namespace Drevovyroba.Infrastructure.Seeding;

/// <summary>
/// Demo data (kap. 15 návrhu). Plní se přes stejné mappery do SQL i JSON, takže obě úložiště mají stejný výchozí stav.
/// Data jsou relativní k dnešku (dnešní plány jízd řidičů).
/// </summary>
public static class DemoDataSeeder
{
    public const string DemoPassword = "Heslo123!";

    public static void Seed(IDataStoreFactory factory, IClock clock, IDistanceService distance)
    {
        using var uow = factory.CreateUnitOfWork();
        var now = clock.Now;
        var today = DateOnly.FromDateTime(now);
        var year = now.Year;

        // Dodavatelé
        var beskydy = Add(uow.Suppliers, new Supplier("Lesy Beskydy s.r.o.", new Address("Lesní 15", "Frýdlant nad Ostravicí", "73911"), "558111222", 25, 1));
        var odry = Add(uow.Suppliers, new Supplier("Pila Odry a.s.", new Address("Pilařská 3", "Odry", "74235"), "556333444", 40, 2));

        // Suroviny
        var smrk = Add(uow.RawMaterials, new RawMaterial("Smrk", 3000, 2000, beskydy));
        var buk = Add(uow.RawMaterials, new RawMaterial("Buk", 1500, 1500, beskydy));
        var dub = Add(uow.RawMaterials, new RawMaterial("Dub", 700, 1500, odry));

        // Výrobky a receptury
        Product P(string name, ProductType t, string desc, string unit, decimal kg, decimal price, decimal stock, decimal min,
            params (RawMaterial m, decimal share)[] recipe)
        {
            var p = new Product(name, t, desc, unit, kg, new Money(price), stock, min);
            foreach (var (m, share) in recipe) p.AddRecipeItem(m, share);
            return Add(uow.Products, p);
        }
        var logsOak = P("Polínka dub 33 cm", ProductType.Logs, "Suchá dubová polínka, vysoká výhřevnost.", "1 prms", 450, 2300, 0, 900, (dub, 100));
        var logsBeech = P("Polínka buk 33 cm", ProductType.Logs, "Bukové štípané dřevo, vysušené pod 20 %.", "1 prms", 450, 2200, 1350, 900, (buk, 100));
        var logsSpruce = P("Polínka smrk 33 cm", ProductType.Logs, "Smrková polínka na zátop i do krbu.", "1 prms", 400, 1600, 2000, 800, (smrk, 100));
        var briqMix = P("Brikety smrk/dub", ProductType.Briquettes, "Lisované brikety ze smrkových a dubových pilin.", "balení 10 kg", 10, 75, 200, 500, (smrk, 60), (dub, 40));
        var briqBeech = P("Brikety buk", ProductType.Briquettes, "Bukové brikety RUF, dlouhé hoření.", "balení 10 kg", 10, 85, 1000, 500, (buk, 100));
        var pellets = P("Pelety smrk", ProductType.Pellets, "Smrkové pelety 6 mm, norma ENplus A1.", "pytel 15 kg", 15, 110, 1500, 600, (smrk, 100));

        // Stroje
        var splitter = Add(uow.Machines, new Machine("Štípačka", ProductType.Logs, 800));
        var press = Add(uow.Machines, new Machine("Briketovací lis", ProductType.Briquettes, 300));
        Add(uow.Machines, new Machine("Peletovací linka", ProductType.Pellets, 400));

        // Zaměstnanci (heslo všem Heslo123!)
        Employee E(string login, string first, string last, string phone, Role role)
        {
            var e = new Employee(first, last, phone, role);
            var salt = PasswordHasher.GenerateSalt();
            e.AssignAccount(login, PasswordHasher.GetHash(DemoPassword, salt), salt);
            return Add(uow.Employees, e);
        }
        E("vlastnik", "Martin", "Dřevěný", "603100200", Role.Owner);
        var op1 = E("operator1", "Petr", "Kovář", "603100201", Role.Operator);
        E("operator2", "Lukáš", "Bednář", "603100202", Role.Operator);
        var drv1 = E("ridic1", "Tomáš", "Vozka", "603100203", Role.Driver);
        var drv2 = E("ridic2", "Jiří", "Kolář", "603100204", Role.Driver);

        // Zákazníci
        Customer C(string first, string last, string email, string phone, Address a, bool registered)
        {
            var c = new Customer(first, last, email, phone, a);
            if (registered)
            {
                var salt = PasswordHasher.GenerateSalt();
                c.Register(PasswordHasher.GetHash(DemoPassword, salt), salt);
            }
            return Add(uow.Customers, c);
        }
        var novak = C("Jan", "Novák", "novak@example.cz", "777111222", new Address("Hlavní 12", "Ostrava", "70200"), true);
        var svoboda = C("Petra", "Svobodová", "svoboda@example.cz", "777333444", new Address("Masarykova 5", "Opava", "74601"), true);
        var dvorak = C("Karel", "Dvořák", "dvorak@example.cz", "777555666", new Address("Dlouhá 8", "Havířov", "73601"), false);

        var prices = new Domain.Pricing.PriceCalculator();
        Order O(Customer c, OrderStatus status, DateOnly date, params (Product p, int qty)[] items)
        {
            var addr = c.Address!;
            var o = new Order(DocumentNumberGenerator.Instance.NextOrderNumber(uow, year), c, addr, c.Phone!, null,
                distance.GetDistance(addr).Km, null);
            foreach (var (p, q) in items) o.AddItem(p, q, p.Type == ProductType.Logs ? new LogDimensions(33, 15) : null, null);
            var goods = o.Items.Aggregate(Money.Zero, (s, i) => s.Add(i.Subtotal));
            var pr = prices.Calculate(goods, o.WeightKg, o.DistanceKm);
            o.SetPricing(pr.Goods, pr.Shipping, pr.Discount);
            o.Confirm(status == OrderStatus.PripravenoKZavozu ? OrderStatus.VeVyrobe : status, new DeliveryEstimate(date, "demo"));
            if (status == OrderStatus.PripravenoKZavozu) o.TryMarkReadyForDelivery(0);
            return Add(uow.Orders, o);
        }

        // OBJ-0001: Novák, 120 balení briket smrk/dub – 200 kg ze skladu, 1 000 kg ve výrobě (PR-001 běží na lisu #02)
        var o1 = O(novak, OrderStatus.VeVyrobe, WorkCalendar.AddWorkingDays(today, 2), (briqMix, 120));
        briqMix.Reserve(200);
        var pr1 = Add(uow.ProductionTasks, new ProductionTask(DocumentNumberGenerator.Instance.NextTaskNumber(uow, year), briqMix, o1, 1000, Priority.Normalni));
        smrk.Reserve(600);
        dub.Reserve(400);
        pr1.Start(press, op1, now.AddHours(-1));

        // PR-002: doplnění dubových polínek do minima (ve frontě štípačky)
        Add(uow.ProductionTasks, new ProductionTask(DocumentNumberGenerator.Instance.NextTaskNumber(uow, year), logsOak, null, 900, Priority.Normalni));

        // Dnešní rozvozy řidiče ridic2 (poslední zastávka 15:20 → zpoždění > 40 min vyvolá alternativu UC-19)
        var o2 = O(svoboda, OrderStatus.Prijato, today, (logsSpruce, 1));
        logsSpruce.Reserve(o2.WeightKg);
        var o3 = O(dvorak, OrderStatus.PripravenoKZavozu, today, (pellets, 20));
        pellets.Reserve(o3.WeightKg);
        var o4 = O(novak, OrderStatus.Prijato, today, (briqBeech, 5));
        briqBeech.Reserve(o4.WeightKg);

        var route2 = Add(uow.Routes, new DailyRoute(today, drv2));
        foreach (var (order, time) in new[] { (o4, new TimeOnly(13, 0)), (o3, new TimeOnly(14, 10)), (o2, new TimeOnly(15, 20)) })
        {
            var t = new DeliveryTask(order);
            route2.Add(t);
            t.SetPlannedTime(today.ToDateTime(time));
        }

        // Potvrzený požadavek na dub u Pily Odry s vyzvednutím v dnešním plánu ridic1
        var request = new SupplyRequest(odry);
        request.AddOrIncrease(dub, 2000);
        request.Confirm();
        Add(uow.SupplyRequests, request);
        var route1 = Add(uow.Routes, new DailyRoute(today, drv1));
        var pickup = new PickupTask(request);
        route1.Add(pickup);
        pickup.SetPlannedTime(today.ToDateTime(new TimeOnly(7, 50)));

        uow.Notifications.Add(new Notification(null, Severity.Info,
            "Vítejte v IS Dřevovýroba. Demo data: dub je pod minimem, u Pily Odry je potvrzený požadavek na 2 000 kg (vyzvedne ridic1)."));

        uow.Commit();
        _ = logsBeech;
        _ = splitter;
    }

    private static T Add<T>(IRepository<T> repo, T entity) where T : BaseEntity
    {
        repo.Add(entity);
        return entity;
    }
}
