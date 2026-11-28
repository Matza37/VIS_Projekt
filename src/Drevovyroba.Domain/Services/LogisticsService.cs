using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Domain.Events;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;
using Drevovyroba.Domain.Scheduling;
using Drevovyroba.Domain.Security;

namespace Drevovyroba.Domain.Services;

/// <summary>Fasáda UC-09, UC-16–19, UC-21 a UC-22 (plán jízd, řidiči, přepočet termínů).</summary>
public sealed class LogisticsService(ServiceContext context) : ApplicationService(context)
{
    // ---------------- Vlastník ----------------

    /// <summary>UC-09: vygenerování denního plánu jízd (rozvozy + vyzvednutí surovin).</summary>
    public OperationResult GeneratePlan(CurrentUser user, DateOnly date) => Run(nameof(GeneratePlan), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        var drivers = uow.Employees.GetByRole(Role.Driver).Where(d => d.Active).OrderBy(d => d.Id).ToList();
        if (drivers.Count == 0) throw new DomainException("Není žádný aktivní řidič.");

        // 1. Kandidáti: objednávky k závozu s termínem ≤ den plánu a potvrzené požadavky bez úkolu.
        var (orderIds, requestIds) = uow.Routes.GetScheduledReferences();
        var creators = new List<RouteTaskCreator>();
        creators.AddRange(uow.Orders.GetByStatus(OrderStatus.Prijato, OrderStatus.PripravenoKZavozu)
            .Where(o => o.EstimatedDelivery <= date && !orderIds.Contains(o.Id)).Select(o => new DeliveryTaskCreator(o)));
        creators.AddRange(uow.SupplyRequests.GetByStatus(SupplyRequestStatus.Potvrzeno)
            .Where(r => !requestIds.Contains(r.Id)).Select(r => new PickupTaskCreator(r)));
        if (creators.Count == 0) return OperationResult.Ok($"Pro {date:d.M.yyyy} není co plánovat.", []);

        var routes = new List<DailyRoute>();
        foreach (var d in drivers)
        {
            var r = uow.Routes.GetByDriverAndDate(d.Id, date);
            if (r is null) { r = new DailyRoute(date, d); uow.Routes.Add(r); }
            if (r.Status != RouteStatus.Dokonceno) routes.Add(r);
        }
        if (routes.Count == 0) throw new DomainException("Všechny plány na tento den jsou dokončené.");

        // 2. Střídavé rozdělení mezi řidiče do kapacity vozu, 5. úkoly vytváří Factory Method.
        var added = routes.ToDictionary(r => r, _ => new List<RouteTask>());
        var unassigned = new List<string>();
        var i = 0;
        foreach (var c in creators.OrderBy(c => c.DistanceKm))
        {
            DailyRoute? target = null;
            for (var k = 0; k < routes.Count && target is null; k++)
            {
                var r = routes[(i + k) % routes.Count];
                if (r.LoadKg + c.WeightKg <= DailyRoute.VehicleCapacityKg) target = r;
            }
            i++;
            if (target is null) { unassigned.Add($"Nevešlo se do kapacity vozů ({Kg.Format(c.WeightKg)})."); continue; }
            added[target].Add(c.AddTo(target));
        }

        // 3.–4. Pořadí podle vzdálenosti a výpočet časů.
        foreach (var (route, tasks) in added.Where(a => a.Value.Count > 0)) RouteScheduler.AssignTimes(route, tasks);
        var summary = string.Join("; ", added.Where(a => a.Value.Count > 0).Select(a => $"{a.Key.Driver.DisplayName}: {a.Value.Count} úkolů"));
        return Result($"Plán jízd na {date:d.M.yyyy} vygenerován. {summary}", Complete(uow), unassigned);
    });

    public IReadOnlyList<RouteDto> GetPlans(CurrentUser user, DateOnly date) => Run(nameof(GetPlans), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        return uow.Routes.GetByDate(date).OrderBy(r => r.Driver.Id).Select(r => r.ToDto()).ToList();
    });

    // ---------------- Řidič ----------------

    /// <summary>UC-16: dnešní plán jízd řidiče (vlastník zadá driverId).</summary>
    public RouteDto? GetDriverPlan(CurrentUser user, int? driverId = null) => Run(nameof(GetDriverPlan), uow =>
        FindRoute(uow, user, driverId)?.ToDto());

    public OperationResult StartRoute(CurrentUser user, int? driverId = null) => Run(nameof(StartRoute), uow =>
    {
        var route = FindRoute(uow, user, driverId) ?? throw new DomainException("Na dnešek nemáte plán jízd.");
        route.Start();
        uow.AddEvent(new RouteStartedEvent(user.Id, route));
        return Result($"Trasa zahájena ({route.Tasks.Count} zastávek). Zákazníci dostali zprávu, že je zboží na cestě.", Complete(uow));
    });

    public RouteTaskDto GetTask(CurrentUser user, int taskId) => Run(nameof(GetTask), uow =>
        LoadTask<RouteTask>(uow, user, taskId).Task.ToDto());

    /// <summary>UC-17: potvrzení naložení surovin (alt. 3.1–3.5: dodavatel nemá plné množství).</summary>
    public OperationResult ConfirmLoading(CurrentUser user, int taskId, IReadOnlyDictionary<int, decimal> loadedByMaterialId) => Run(nameof(ConfirmLoading), uow =>
    {
        var (route, task) = LoadTask<PickupTask>(uow, user, taskId);
        if (route.Status != RouteStatus.Probiha) throw new DomainException("Nejprve zahajte trasu.");
        task.ConfirmLoaded(loadedByMaterialId);                             // krok 4–5 / 3.2–3.3

        var warnings = new List<string>();
        var impacted = false;
        SupplyRequest? proposal = null;
        if (task.HasShortage())
        {
            // 3.4: pokryje naložené množství + volný sklad suroviny pro čekající výrobu?
            var demand = Inventory.QueuedDemand(uow.ProductionTasks.GetOpen());
            var missing = new List<(RawMaterial, decimal)>();
            foreach (var line in task.Lines.Where(l => l.Shortage > 0))
            {
                var available = line.RawMaterial.AvailableKg + (line.LoadedKg ?? 0);
                var need = demand.GetValueOrDefault(line.RawMaterial);
                warnings.Add($"{line.RawMaterial.Name}: naloženo {Kg.Format(line.LoadedKg ?? 0)} z {Kg.Format(line.OrderedKg)} (chybí {Kg.Format(line.Shortage)}).");
                if (available < need)
                {
                    impacted = true;
                    missing.Add((line.RawMaterial, Kg.CeilTo100(line.Shortage)));
                    warnings.Add($"Nedostatek pro čekající výrobu: potřeba {Kg.Format(need)}, k dispozici po příjezdu {Kg.Format(available)}.");
                }
            }
            if (impacted)                                                    // 3.5
            {
                proposal = SupplyPlanner.Propose(uow, missing).FirstOrDefault();
                warnings.Add("Vlastník dostal varování a vznikl návrh doobjednání chybějícího množství.");
            }
            else warnings.Add("Čekající výroba není ohrožena.");
        }
        uow.AddEvent(new LoadingConfirmedEvent(user.Id, task, impacted, proposal));
        return Result($"Naložení potvrzeno, úkol je „Na cestě“. Suroviny se naskladní po příjezdu (UC-22).", Complete(uow), warnings);
    });

    /// <summary>UC-22: potvrzení příjezdu a naskladnění surovin.</summary>
    public OperationResult ConfirmArrival(CurrentUser user, int taskId) => Run(nameof(ConfirmArrival), uow =>
    {
        var (route, task) = LoadTask<PickupTask>(uow, user, taskId);
        task.Complete();
        foreach (var line in task.Lines) line.RawMaterial.Receive(line.LoadedKg ?? 0);
        task.SupplyRequest.MarkStocked();

        // Objednávky čekající na materiál, jejichž výroba je nyní pokrytá, přejdou do stavu „Ve výrobě“.
        var released = new List<Order>();
        var open = uow.ProductionTasks.GetOpen();
        var waiting = uow.Orders.GetByStatus(OrderStatus.CekaNaMaterial).OrderBy(o => o.Id).ToList();
        var free = uow.RawMaterials.GetAll().ToDictionary(m => m, m => m.AvailableKg);
        foreach (var (m, kg) in Inventory.QueuedDemand(open.Where(t => t.Order is null || !waiting.Contains(t.Order))))
            free[m] = free.GetValueOrDefault(m) - kg;
        foreach (var o in waiting)
        {
            var need = Inventory.QueuedDemand(open.Where(t => t.Order == o));
            if (need.All(n => free.GetValueOrDefault(n.Key) >= n.Value))
            {
                foreach (var (m, kg) in need) free[m] -= kg;
                o.MarkInProduction();
                released.Add(o);
                uow.AddEvent(new OrderStatusChangedEvent(user.Id, o, OrderStatus.CekaNaMaterial));
            }
        }
        route.TryComplete();
        uow.AddEvent(new ArrivalConfirmedEvent(user.Id, task, released));
        return Result("Příjezd potvrzen, suroviny naskladněny.", Complete(uow),
            released.Select(o => $"Objednávka {o.Number} už nečeká na materiál → Ve výrobě."));
    });

    /// <summary>UC-18: potvrzení doručení objednávky.</summary>
    public OperationResult ConfirmDelivery(CurrentUser user, int taskId) => Run(nameof(ConfirmDelivery), uow =>
    {
        var (route, task) = LoadTask<DeliveryTask>(uow, user, taskId);
        task.Complete();
        task.Order.MarkDelivered();
        foreach (var (product, kg) in task.Order.RequiredProducts()) product.ShipReserved(kg);
        route.TryComplete();
        uow.AddEvent(new DeliveryConfirmedEvent(user.Id, task));
        return Result($"Objednávka {task.Order.Number} doručena.", Complete(uow));
    });

    /// <summary>UC-19: nahlášení zpoždění na trase (alt. 4.1–4.5: doručení dnes nelze → přesun na další pracovní den).</summary>
    public OperationResult ReportDelay(CurrentUser user, int minutes, int? driverId = null) => Run(nameof(ReportDelay), uow =>
    {
        var route = FindRoute(uow, user, driverId) ?? throw new DomainException("Na dnešek nemáte plán jízd.");
        var result = route.ApplyDelay(minutes, WorkingHours.Delivery);      // krok 3–4
        var nextDay = WorkCalendar.NextWorkingDay(route.Date);
        var warnings = new List<string>();
        if (result.HasOverflow)                                              // alt. 4.1–4.4
        {
            warnings.Add($"Doručení dnes není možné (konec rozvozu {WorkingHours.Delivery.End:HH:mm}). Přesunuto na {nextDay:d.M.yyyy}:");
            foreach (var t in result.Overflow)
            {
                route.Remove(t, nextDay);
                if (t is DeliveryTask d) d.Order.ReturnFromRoute(nextDay);
                warnings.Add($"  • {t.Describe()}");
            }
        }
        route.TryComplete();
        uow.AddEvent(new RouteDelayedEvent(user.Id, route, minutes, result, nextDay));  // krok 5 / 4.5 (Observer)
        var times = string.Join(", ", result.Shifted.Select(s => $"#{s.Task.Sequence} {s.OldTime:HH:mm}→{s.NewTime:HH:mm}"));
        return Result($"Zpoždění {minutes} min zapsáno. Nové časy: {(times.Length == 0 ? "–" : times)}. Dotčení zákazníci dostali zprávu.",
            Complete(uow), warnings);
    });

    // ---------------- Čas (UC-21) ----------------

    /// <summary>UC-21: přepočet termínů zpožděných / ohrožených objednávek.</summary>
    public OperationResult RecalculateDelayedOrders(CurrentUser user) => Run(nameof(RecalculateDelayedOrders), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        var findings = new List<string>();
        var open = uow.ProductionTasks.GetOpen();
        var (scheduledOrders, _) = uow.Routes.GetScheduledReferences();
        foreach (var o in uow.Orders.GetByStatus(OrderStatus.Prijato, OrderStatus.VeVyrobe, OrderStatus.CekaNaMaterial, OrderStatus.PripravenoKZavozu))
        {
            var oldDate = o.EstimatedDelivery;
            if (o.Status is OrderStatus.Prijato or OrderStatus.PripravenoKZavozu)
            {
                if (oldDate >= Today || scheduledOrders.Contains(o.Id)) continue;
                o.Reschedule(WorkCalendar.IsWorkingDay(Today) ? Today : WorkCalendar.NextWorkingDay(Today));
                uow.AddEvent(new OrderRescheduledEvent(user.Id, o, oldDate, "nestihlo se doručit v termínu"));
                findings.Add($"{o.Number}: {oldDate:d.M.} → {o.EstimatedDelivery:d.M.yyyy}");
                continue;
            }

            var own = open.Where(t => t.Order == o).ToList();
            if (own.Count == 0) continue;
            var firstCreated = own.Min(t => t.CreatedAt);
            var queue = open.Where(t => t.Order != o && t.CreatedAt < firstCreated);
            var productionKg = own.GroupBy(t => t.Product.Type).ToDictionary(g => g.Key, g => g.Sum(t => t.PlannedKg));
            var materials = o.Status == OrderStatus.CekaNaMaterial
                ? own.SelectMany(t => t.Product.Recipe.Select(r => r.RawMaterial)).Distinct() : [];
            var ctx = EstimateContextBuilder.Build(uow, Today, productionKg, queue, materials);
            if (ctx.AffectedByBreakdown)
            {
                if (!o.AtRisk) { o.MarkAtRisk(); findings.Add($"{o.Number}: ohrožena (stroj v poruše)"); }
                continue;
            }
            var scenario = o.Status == OrderStatus.CekaNaMaterial ? StockScenario.MaterialNeeded : StockScenario.ProductionNeeded;
            var estimate = Context.Estimator.Estimate(scenario, ctx);
            if (estimate.Date > oldDate)
            {
                o.Reschedule(estimate.Date);
                uow.AddEvent(new OrderRescheduledEvent(user.Id, o, oldDate, estimate.Reason));
                findings.Add($"{o.Number}: {oldDate:d.M.} → {estimate.Date:d.M.yyyy} ({estimate.Reason})");
            }
        }
        var commit = Complete(uow);
        return Result(findings.Count == 0 ? "Přepočet termínů: žádná objednávka se neposouvá." : $"Přepočet termínů: {findings.Count} změn.",
            commit, findings);
    });

    // ---------------- Pomocné ----------------

    private DailyRoute? FindRoute(IUnitOfWork uow, CurrentUser user, int? driverId)
    {
        AuthorizationService.Require(user, Role.Driver);
        var id = user.Role == Role.Driver ? user.Id ?? 0 : driverId ?? throw new DomainException("Vyberte řidiče.");
        return uow.Routes.GetByDriverAndDate(id, Today);
    }

    private static (DailyRoute Route, T Task) LoadTask<T>(IUnitOfWork uow, CurrentUser user, int taskId) where T : RouteTask
    {
        AuthorizationService.Require(user, Role.Driver);
        var route = uow.Routes.GetByTaskId(taskId) ?? throw new NotFoundException("Úkol jízdy nenalezen.");
        if (user.Role == Role.Driver && route.Driver.Id != user.Id) throw new AuthorizationException("Úkol patří jinému řidiči.");
        var task = route.Tasks.FirstOrDefault(t => t.Id == taskId) as T
            ?? throw new DomainException(typeof(T) == typeof(PickupTask) ? "Úkol není vyzvednutí surovin." : "Úkol není rozvoz objednávky.");
        return (route, task);
    }
}
