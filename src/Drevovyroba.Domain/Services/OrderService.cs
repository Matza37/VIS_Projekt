using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Domain.Events;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;
using Drevovyroba.Domain.Pricing;
using Drevovyroba.Domain.Scheduling;
using Drevovyroba.Domain.Security;

namespace Drevovyroba.Domain.Services;

/// <summary>Fasáda UC-01 Vytvoření objednávky, UC-02 Stav objednávky, UC-06 Správa objednávek.</summary>
public sealed class OrderService(ServiceContext context) : ApplicationService(context)
{
    private sealed record OrderDraft(Order Order, DistanceQuote Distance, StockCheckResult Check, DeliveryEstimate Estimate, PriceBreakdown Price);

    // ---------------- UC-01 ----------------

    /// <summary>UC-01 kroky 1–4 (alt. 3.1–3.4, 3a.1–3a.3): kalkulace termínu a ceny. Nic se neukládá.</summary>
    public OrderQuoteDto CreateQuote(CurrentUser user, QuoteRequestDto request) => Run(nameof(CreateQuote), uow =>
    {
        AuthorizationService.Require(user, Role.Customer);
        var customer = ResolveCustomer(uow, user, request.CustomerId);
        var draft = BuildDraft(uow, customer, request, user, "(návrh)", forUpdate: false);
        var quote = ToQuote(Guid.NewGuid(), draft);
        Context.Quotes.Store(new QuoteCache.CachedQuote(request, user, quote, DateTime.Now.Add(QuoteCache.Validity)));
        return quote;
    });

    /// <summary>UC-01 kroky 5–6 (alt. 3.5–3.6, 3a.4–3a.5): závazné potvrzení objednávky.</summary>
    public OrderPlacedDto PlaceOrder(CurrentUser user, PlaceOrderDto dto) => Run(nameof(PlaceOrder), uow =>
    {
        AuthorizationService.Require(user, Role.Customer);
        var cached = Context.Quotes.Get(dto.QuoteId)
            ?? throw new DomainException("Kalkulace vypršela (platí 30 minut). Vytvořte ji prosím znovu.");
        if (cached.User.Login != user.Login) throw new AuthorizationException();

        var customer = ResolveCustomer(uow, user, cached.Request.CustomerId);
        var number = DocumentNumberGenerator.Instance.NextOrderNumber(uow, Clock.Now.Year);
        // Souběh: stav skladu se ověří znovu se zámkem řádků produktů.
        var draft = BuildDraft(uow, customer, cached.Request, user, number, forUpdate: true);
        if (draft.Check.Scenario.ToString() != cached.Quote.Scenario || draft.Estimate.Date > cached.Quote.EstimatedDelivery)
            throw new DomainException("Stav skladu se mezitím změnil. Vytvořte prosím novou kalkulaci a zkontrolujte termín.");

        var order = draft.Order;
        var initial = draft.Check.Scenario switch
        {
            StockScenario.InStock => OrderStatus.Prijato,
            StockScenario.ProductionNeeded => OrderStatus.VeVyrobe,
            _ => OrderStatus.CekaNaMaterial
        };
        order.Confirm(initial, draft.Estimate);
        uow.Orders.Add(order);

        // Rezervace volných výrobků, zbytek = úkoly výroby (jeden úkol na výrobek).
        var notes = new List<string>();
        foreach (var p in draft.Check.Products)
            p.Product.Reserve(p.ReservableKg);
        foreach (var p in draft.Check.MissingProducts)
        {
            var task = new ProductionTask(DocumentNumberGenerator.Instance.NextTaskNumber(uow, Clock.Now.Year), p.Product, order, p.MissingKg, Priority.Normalni);
            uow.ProductionTasks.Add(task);
            notes.Add($"Úkol výroby {task.Number}: {p.Product.Name} {Kg.Format(p.MissingKg)}");
        }

        SupplyRequest? proposal = null;
        if (draft.Check.Scenario == StockScenario.MaterialNeeded)
        {
            var proposals = SupplyPlanner.Propose(uow, draft.Check.MissingMaterials.Select(m => (m.Material, Inventory.ProposedOrderKg(m))));
            proposal = proposals.FirstOrDefault();
            notes.AddRange(proposals.Select(r => $"Návrh požadavku na doskladnění: {r.Describe()}"));
        }

        uow.AddEvent(new OrderCreatedEvent(user.Id, order, draft.Check.Scenario.ToString(), proposal));
        var commit = Complete(uow);
        Context.Quotes.Remove(dto.QuoteId);
        return new OrderPlacedDto(order.Id, order.Number, order.Status.ToString(), order.Status.Text(), order.EstimatedDelivery,
            order.TotalPrice.Amount, commit.Changes, notes);
    });

    private OrderDraft BuildDraft(IUnitOfWork uow, Customer customer, QuoteRequestDto request, CurrentUser user, string number, bool forUpdate)
    {
        if (request.Items is null || request.Items.Count == 0) throw new DomainException("Košík je prázdný.");
        if (string.IsNullOrWhiteSpace(request.Phone)) throw new DomainException("Telefon je povinný.");
        var address = new Address(request.Street, request.City, request.Zip);

        // Krok 2: vzdálenost od mapové služby (Gateway / Service Stub).
        var distance = Context.Distance.GetDistance(address);

        var ids = request.Items.Select(i => i.ProductId).Distinct().ToList();
        var products = (forUpdate ? uow.Products.GetForUpdate(ids) : ids.Select(id => uow.Products.GetById(id)).OfType<Product>().ToList())
            .ToDictionary(p => p.Id);

        var order = new Order(number, customer, address, request.Phone, request.Note, distance.Km,
            user.Role == Role.Customer ? null : user.Id);
        foreach (var item in request.Items)
        {
            if (!products.TryGetValue(item.ProductId, out var product)) throw new NotFoundException($"Výrobek #{item.ProductId} neexistuje.");
            var dims = item.LogLengthCm is { } len ? new LogDimensions(len, item.MaxSplitWidthCm ?? 15) : null;
            DeliveryConfiguration? config = item.Packaging is null && item.MaxMoisturePercent is null && string.IsNullOrWhiteSpace(item.UnloadingNote)
                ? null
                : new DeliveryConfiguration(Enum.TryParse<PackagingType>(item.Packaging, true, out var pt) ? pt : PackagingType.Volne,
                    item.MaxMoisturePercent, item.UnloadingNote);
            order.AddItem(product, item.Quantity, dims, config);
        }

        // Krok 3 / 3.1–3.2 / 3a.1–3a.2: kontrola skladu výrobků a surovin.
        var openTasks = uow.ProductionTasks.GetOpen();
        var check = Inventory.CheckProducts(order.RequiredProducts(), Inventory.QueuedDemand(openTasks));

        // Krok 4 / 3.4 / 3a.3: výpočet termínu (Strategy) a ceny.
        var productionKg = check.MissingProducts.GroupBy(p => p.Product.Type).ToDictionary(g => g.Key, g => g.Sum(p => p.MissingKg));
        var ctx = EstimateContextBuilder.Build(uow, Today, productionKg, openTasks, check.MissingMaterials.Select(m => m.Material));
        var estimate = Context.Estimator.Estimate(check.Scenario, ctx);
        var goods = order.Items.Aggregate(Money.Zero, (sum, i) => sum.Add(i.Subtotal));
        var price = Context.Prices.Calculate(goods, order.WeightKg, distance.Km);
        order.SetPricing(price.Goods, price.Shipping, price.Discount);
        return new OrderDraft(order, distance, check, estimate, price);
    }

    private OrderQuoteDto ToQuote(Guid id, OrderDraft d)
    {
        var lines = d.Order.Items.Select(i =>
        {
            var s = d.Check.Products.First(p => p.Product == i.Product);
            var availability = s.MissingKg == 0 ? "skladem" : $"chybí {Kg.Format(s.MissingKg)} – bude vyrobeno";
            return new QuoteLineDto(i.Product.Name, i.Quantity, i.Product.SaleUnit, i.UnitPrice.Amount, i.Subtotal.Amount, i.WeightKg,
                availability, DtoMapper.ConfigText(i.Dimensions, i.Configuration));
        }).ToList();
        var notes = new List<string>();
        foreach (var m in d.Check.MissingMaterials)
            notes.Add($"Chybí surovina {m.Material.Name} ({Kg.Format(m.MissingKg)}) – bude objednána u dodavatele.");
        return new OrderQuoteDto(id, d.Check.Scenario.ToString(), DeliveryEstimator.ScenarioText(d.Check.Scenario), d.Estimate.Reason,
            d.Estimate.Date, d.Distance.Km, d.Distance.DriveMinutes, lines, d.Price.Goods.Amount, d.Price.Shipping.Amount,
            d.Price.Discount.Amount, d.Price.DiscountName, d.Price.Total.Amount, d.Order.WeightKg, notes, d.Estimate.AtRisk,
            d.Order.DeliveryAddress.ToString(), Context.Distance.Mode);
    }

    private static Customer ResolveCustomer(IUnitOfWork uow, CurrentUser user, int? customerId)
    {
        if (user.Role == Role.Customer)
            return uow.Customers.GetById(user.Id ?? 0) ?? throw new NotFoundException("Zákazník nenalezen.");
        if (customerId is null) throw new DomainException("U telefonické objednávky vyberte zákazníka.");
        return uow.Customers.GetById(customerId.Value) ?? throw new NotFoundException("Zákazník nenalezen.");
    }

    // ---------------- UC-02 / UC-06 ----------------

    public IReadOnlyList<OrderSummaryDto> GetMyOrders(CurrentUser user) => Run(nameof(GetMyOrders), uow =>
    {
        AuthorizationService.Require(user, Role.Customer);
        return uow.Orders.GetByCustomer(user.Id ?? 0).OrderByDescending(o => o.Id).Select(o => o.ToSummary()).ToList();
    });

    public IReadOnlyList<OrderSummaryDto> ListOrders(CurrentUser user, bool includeClosed) => Run(nameof(ListOrders), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        return uow.Orders.GetAll().Where(o => includeClosed || !o.IsClosed).OrderByDescending(o => o.Id).Select(o => o.ToSummary()).ToList();
    });

    public OrderDetailDto GetOrderDetail(CurrentUser user, int orderId) => Run(nameof(GetOrderDetail), uow =>
    {
        AuthorizationService.Require(user, Role.Customer);
        var o = uow.Orders.GetById(orderId) ?? throw new NotFoundException("Objednávka nenalezena.");
        // Zákazník smí vidět jen své objednávky.
        if (user.Role == Role.Customer && o.CustomerId != user.Id) throw new AuthorizationException("Tato objednávka vám nepatří.");
        var messages = uow.CommunicationLogs.GetByOrder(o.Id).OrderByDescending(m => m.SentAt)
            .Select(m => new MessageDto(m.SentAt, m.Channel.ToString(), m.Text)).ToList();
        var production = user.Role == Role.Customer ? [] : uow.ProductionTasks.GetByOrder(o.Id)
            .Select(t => $"{t.Number} {t.Product.Name} {Kg.Format(t.PlannedKg)} – {t.Status.Text()}").ToList();
        var deliveryText = o.AtRisk ? "Termín doručení se upřesňuje" : o.Status == OrderStatus.Doruceno ? "Doručeno" : $"{o.EstimatedDelivery:d.M.yyyy}";
        return new OrderDetailDto(o.ToSummary(), o.DeliveryAddress.ToString(), o.ContactPhone, o.Note, o.DistanceKm, o.GoodsPrice.Amount,
            o.ShippingPrice.Amount, o.Discount.Amount, o.Items.Select(i => i.ToDto()).ToList(), messages, production, deliveryText);
    });

    /// <summary>UC-06: zrušení objednávky – uvolní rezervace výrobků a zruší úkoly výroby ve frontě.</summary>
    public OperationResult CancelOrder(CurrentUser user, int orderId) => Run(nameof(CancelOrder), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        var o = uow.Orders.GetById(orderId) ?? throw new NotFoundException("Objednávka nenalezena.");
        var old = o.Status;
        var tasks = uow.ProductionTasks.GetByOrder(o.Id);
        o.Cancel();
        foreach (var (product, requiredKg) in o.RequiredProducts())
        {
            var stillToProduce = tasks.Where(t => t.IsOpen && t.Product == product).Sum(t => t.PlannedKg);
            product.ReleaseReservation(Math.Max(0, requiredKg - stillToProduce));
        }
        foreach (var t in tasks.Where(t => t.Status == ProductionStatus.VeFronte)) t.Cancel();
        uow.AddEvent(new OrderCancelledEvent(user.Id, o, old));
        return Result($"Objednávka {o.Number} byla zrušena.", Complete(uow));
    });
}
