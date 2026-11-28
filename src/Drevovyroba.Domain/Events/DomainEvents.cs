using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Domain.Events;

public sealed record AuditEntry(string Action, string Entity, BaseEntity? Target, string? OldValue = null, string? NewValue = null);
public sealed record OwnerAlert(Severity Severity, string Text);
public sealed record CustomerMessage(Customer Customer, Order? Order, string Text);

/// <summary>
/// Doménová událost. Každý pozorovatel si z ní vezme, co potřebuje:
/// audit (<see cref="AuditObserver"/>), upozornění vlastníka, zprávy zákazníkům.
/// </summary>
public abstract record DomainEvent(int? UserId)
{
    public virtual IEnumerable<AuditEntry> Audit => [];
    public virtual OwnerAlert? OwnerAlert => null;
    public virtual IEnumerable<CustomerMessage> CustomerMessages => [];
}

/// <summary>Pozorovatel (Observer).</summary>
public interface IDomainEventObserver
{
    void Handle(DomainEvent domainEvent, IUnitOfWork uow);
}

/// <summary>Subjekt (Observer) – rozesílá události registrovaným pozorovatelům.</summary>
public sealed class DomainEventPublisher
{
    private readonly List<IDomainEventObserver> _observers = [];

    public void Subscribe(IDomainEventObserver observer) => _observers.Add(observer);
    public void Unsubscribe(IDomainEventObserver observer) => _observers.Remove(observer);
    public IReadOnlyList<IDomainEventObserver> Observers => _observers;

    public void Publish(DomainEvent domainEvent, IUnitOfWork uow)
    {
        foreach (var o in _observers) o.Handle(domainEvent, uow);
    }
}

// ---------- Objednávky ----------

public sealed record OrderCreatedEvent(int? UserId, Order Order, string Scenario, SupplyRequest? Proposal) : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit =>
        [new("ORDER_CREATED", "orders", Order, null, $"{Order.Number}; {Order.Status}; {Order.TotalPrice}; termín {Order.EstimatedDelivery:d.M.yyyy}")];

    public override OwnerAlert? OwnerAlert => Order.Status == OrderStatus.CekaNaMaterial
        ? new(Severity.Warning, $"Objednávka {Order.Number} čeká na materiál – vznikl návrh požadavku na doskladnění ({Proposal?.Describe()}).")
        : null;
}

public sealed record OrderCancelledEvent(int? UserId, Order Order, OrderStatus OldStatus) : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit => [new("ORDER_CANCELLED", "orders", Order, OldStatus.ToString(), Order.Status.ToString())];
    public override IEnumerable<CustomerMessage> CustomerMessages =>
        [new(Order.Customer, Order, $"Dřevovýroba: objednávka {Order.Number} byla zrušena.")];
}

public sealed record OrderStatusChangedEvent(int? UserId, Order Order, OrderStatus OldStatus) : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit => [new("ORDER_STATUS_CHANGED", "orders", Order, OldStatus.ToString(), Order.Status.ToString())];
}

/// <summary>UC-21 – objednávka dostala pozdější termín nebo je ohrožená.</summary>
public sealed record OrderRescheduledEvent(int? UserId, Order Order, DateOnly OldDate, string Reason) : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit =>
        [new("ORDER_STATUS_CHANGED", "orders", Order, $"termín {OldDate:d.M.yyyy}", $"termín {Order.EstimatedDelivery:d.M.yyyy} ({Reason})")];
    public override OwnerAlert? OwnerAlert =>
        new(Severity.Warning, $"Objednávka {Order.Number}: termín posunut z {OldDate:d.M.} na {Order.EstimatedDelivery:d.M.yyyy} ({Reason}).");
    public override IEnumerable<CustomerMessage> CustomerMessages =>
        [new(Order.Customer, Order, $"Dřevovýroba: nový předpokládaný termín doručení objednávky {Order.Number} je {Order.EstimatedDelivery:d.M.yyyy}.")];
}

// ---------- Sklad ----------

public sealed record StockAdjustedEvent(int? UserId, string Entity, BaseEntity Target, string Name, decimal OldKg, decimal NewKg, string Reason)
    : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit =>
        [new("STOCK_ADJUSTED", Entity, Target, $"{Name}: {OldKg:N1} kg", $"{NewKg:N1} kg; důvod: {Reason}")];
}

public sealed record MinimumStockEvent(int? UserId, IReadOnlyList<string> Findings) : DomainEvent(UserId)
{
    public override OwnerAlert? OwnerAlert => Findings.Count == 0 ? null
        : new(Severity.Warning, "Kontrola minimálních zásob: " + string.Join("; ", Findings));
}

// ---------- Výroba ----------

public sealed record ProductionStartedEvent(int? UserId, ProductionTask Task) : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit =>
        [new("PRODUCTION_STARTED", "production_tasks", Task, ProductionStatus.VeFronte.ToString(), $"{Task.Status}; stroj {Task.Machine?.Code}")];
}

public sealed record ProductionFinishedEvent(int? UserId, ProductionTask Task, FinishResult Result, ProductionTask? Remainder)
    : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit
    {
        get
        {
            yield return new("PRODUCTION_FINISHED", "production_tasks", Task, ProductionStatus.Probiha.ToString(),
                $"{Task.Status}; vyrobeno {Result.ActualKg:N1} kg z {Task.PlannedKg:N1} kg");
            if (Result.HasLoss)
                yield return new("PRODUCTION_LOSS", "production_tasks", Task, $"plán {Task.PlannedKg:N1} kg",
                    $"ztráta {Result.LossKg:N1} kg (vadné dřevo)" + (Remainder is null ? "" : $"; nový úkol {Remainder.Number}"));
        }
    }
}

public sealed record MachineBreakdownEvent(int? UserId, Machine Machine, ProductionTask Task, IReadOnlyList<Order> AffectedOrders, string Description)
    : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit =>
        [new("FAULT_REPORTED", "machines", Machine, MachineStatus.VProvozu.ToString(), $"{Machine.Status}; {Description}")];

    public override OwnerAlert? OwnerAlert => new(Severity.Critical,
        $"PORUCHA stroje {Machine.Code} {Machine.Name}: {Description}. Pozastaven úkol {Task.Number}" +
        (AffectedOrders.Count > 0 ? $"; ohrožené objednávky: {string.Join(", ", AffectedOrders.Select(o => o.Number))}." : "."));

    public override IEnumerable<CustomerMessage> CustomerMessages => AffectedOrders.Select(o =>
        new CustomerMessage(o.Customer, o, $"Dřevovýroba: termín doručení objednávky {o.Number} se upřesňuje (technická porucha). Ozveme se."));
}

public sealed record MachineDelayEvent(int? UserId, Machine Machine, ProductionTask Task, FaultType Type, int Minutes) : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit =>
        [new("FAULT_REPORTED", "production_tasks", Task, null, $"{Type}; zdržení {Minutes} min; nový konec {Task.EstimatedEnd:HH:mm}")];
}

public sealed record MachineRepairedEvent(int? UserId, Machine Machine, ProductionTask? ResumedTask) : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit =>
        [new("MACHINE_REPAIRED", "machines", Machine, MachineStatus.Porucha.ToString(), Machine.Status.ToString())];
    public override OwnerAlert? OwnerAlert => new(Severity.Info,
        $"Stroj {Machine.Code} {Machine.Name} je opět v provozu" + (ResumedTask is null ? "." : $", pokračuje úkol {ResumedTask.Number}."));
}

// ---------- Logistika ----------

public sealed record LoadingConfirmedEvent(int? UserId, PickupTask Task, bool ProductionImpacted, SupplyRequest? NewProposal)
    : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit
    {
        get
        {
            yield return new("LOADING_CONFIRMED", "route_tasks", Task, RouteTaskStatus.Planovano.ToString(),
                string.Join(", ", Task.Lines.Select(l => $"{l.RawMaterial.Name} {l.LoadedKg:N0}/{l.OrderedKg:N0} kg")));
            if (Task.HasShortage())
                yield return new("LOADING_SHORTAGE", "supply_requests", Task.SupplyRequest, null,
                    string.Join(", ", Task.Lines.Where(l => l.Shortage > 0).Select(l => $"{l.RawMaterial.Name} chybí {l.Shortage:N0} kg")));
        }
    }

    public override OwnerAlert? OwnerAlert => ProductionImpacted
        ? new(Severity.Warning,
            $"Dodavatel {Task.SupplyRequest.Supplier.Name} nedodal plné množství ({string.Join(", ", Task.Lines.Where(l => l.Shortage > 0).Select(l => $"{l.RawMaterial.Name} chybí {l.Shortage:N0} kg"))}). " +
            $"Suroviny nepokryjí čekající výrobu – vytvořen návrh doobjednání: {NewProposal?.Describe()}.")
        : null;
}

public sealed record ArrivalConfirmedEvent(int? UserId, PickupTask Task, IReadOnlyList<Order> OrdersReleased) : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit =>
        [new("ARRIVAL_CONFIRMED", "route_tasks", Task, RouteTaskStatus.NaCeste.ToString(),
            "naskladněno: " + string.Join(", ", Task.Lines.Select(l => $"{l.RawMaterial.Name} {l.LoadedKg:N0} kg")))];
}

public sealed record DeliveryConfirmedEvent(int? UserId, DeliveryTask Task) : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit =>
        [new("DELIVERY_CONFIRMED", "orders", Task.Order, OrderStatus.NaCeste.ToString(), Task.Order.Status.ToString())];
    public override IEnumerable<CustomerMessage> CustomerMessages =>
        [new(Task.Order.Customer, Task.Order, $"Dřevovýroba: objednávka {Task.Order.Number} byla doručena. Děkujeme!")];
}

public sealed record RouteStartedEvent(int? UserId, DailyRoute Route) : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit =>
        [new("ORDER_STATUS_CHANGED", "daily_routes", Route, RouteStatus.Planovano.ToString(), RouteStatus.Probiha.ToString())];
    public override IEnumerable<CustomerMessage> CustomerMessages => Route.Tasks.OfType<DeliveryTask>()
        .Where(t => t.Status == RouteTaskStatus.NaCeste)
        .Select(t => new CustomerMessage(t.Order.Customer, t.Order,
            $"Dřevovýroba: objednávka {t.Order.Number} je na cestě, předpokládaný příjezd v {t.PlannedTime:HH:mm}."));
}

public sealed record RouteDelayedEvent(int? UserId, DailyRoute Route, int Minutes, DelayResult Result, DateOnly PostponedTo)
    : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit
    {
        get
        {
            yield return new("DELAY_REPORTED", "daily_routes", Route, null, $"zpoždění {Minutes} min; posunuto zastávek: {Result.Shifted.Count + Result.Overflow.Count}");
            foreach (var t in Result.Overflow)
                yield return new("DELIVERY_POSTPONED", "route_tasks", t, RouteTaskStatus.NaCeste.ToString(), $"Presunuto na {PostponedTo:d.M.yyyy}: {t.Describe()}");
        }
    }

    public override OwnerAlert? OwnerAlert => Result.HasOverflow
        ? new(Severity.Warning, $"Řidič {Route.Driver.DisplayName} hlásí zpoždění {Minutes} min – doručení dnes není možné, " +
            $"přesunuto na {PostponedTo:d.M.yyyy}: {string.Join("; ", Result.Overflow.Select(t => t.Describe()))}.")
        : null;

    public override IEnumerable<CustomerMessage> CustomerMessages
    {
        get
        {
            foreach (var (task, _, newTime) in Result.Shifted)
                if (task is DeliveryTask d)
                    yield return new(d.Order.Customer, d.Order,
                        $"Dřevovýroba: řidič má zpoždění, objednávka {d.Order.Number} dorazí přibližně v {newTime:HH:mm}.");
            foreach (var task in Result.Overflow)
                if (task is DeliveryTask d)
                    yield return new(d.Order.Customer, d.Order,
                        $"Dřevovýroba: omlouváme se, objednávku {d.Order.Number} dnes kvůli zpoždění nestihneme. Doručíme {PostponedTo:d.M.yyyy}.");
        }
    }
}

public sealed record CommandExecutedEvent(int? UserId, string CommandName, bool Success, string Result) : DomainEvent(UserId)
{
    public override IEnumerable<AuditEntry> Audit => [new("CONSOLE_COMMAND", "commands", null, CommandName, (Success ? "OK: " : "CHYBA: ") + Result)];
}

public sealed record LoginFailedEvent(string Login) : DomainEvent((int?)null)
{
    public override IEnumerable<AuditEntry> Audit => [new("LOGIN_FAILED", "user_accounts", null, null, Login)];
}
