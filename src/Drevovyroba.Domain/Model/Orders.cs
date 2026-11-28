using Drevovyroba.Domain.Common;

namespace Drevovyroba.Domain.Model;

/// <summary>Položka objednávky (Dependent Mapping – order_items nemá vlastní životní cyklus).</summary>
public sealed class OrderItem
{
    public int Id { get; internal set; }
    public Product Product { get; internal set; } = null!;
    public int Quantity { get; internal set; }
    public Money UnitPrice { get; internal set; } = Money.Zero;
    public LogDimensions? Dimensions { get; internal set; }
    public DeliveryConfiguration? Configuration { get; internal set; }

    internal OrderItem() { }

    internal OrderItem(Product product, int quantity, LogDimensions? dimensions, DeliveryConfiguration? configuration)
    {
        if (quantity <= 0) throw new DomainException("Množství musí být kladné celé číslo.");
        if (dimensions is not null && product.Type != ProductType.Logs)
            throw new DomainException("Rozměry polen lze zadat jen u polínek.");
        Product = product;
        Quantity = quantity;
        UnitPrice = product.Price;
        Dimensions = dimensions;
        Configuration = configuration;
    }

    public decimal WeightKg => Product.WeightOf(Quantity);
    public Money Subtotal => UnitPrice.Multiply(Quantity);
}

/// <summary>Objednávka zákazníka (agregát: Order + OrderItem). Stavové přechody hlídá <see cref="EnsureTransition"/>.</summary>
public class Order : BaseEntity
{
    public const decimal MaxWeightKg = 20_000m;
    public const decimal MaxDistanceKm = 100m;

    public string Number { get; internal set; } = "";
    public OrderStatus Status { get; internal set; }
    public decimal DistanceKm { get; internal set; }
    public DateOnly EstimatedDelivery { get; internal set; }
    public Address DeliveryAddress { get; internal set; } = null!;
    public string ContactPhone { get; internal set; } = "";
    public string? Note { get; internal set; }
    public Money GoodsPrice { get; internal set; } = Money.Zero;
    public Money ShippingPrice { get; internal set; } = Money.Zero;
    public Money Discount { get; internal set; } = Money.Zero;
    public Money TotalPrice { get; internal set; } = Money.Zero;
    public bool AtRisk { get; internal set; }
    public int? CreatedByEmployeeId { get; internal set; }

    internal List<OrderItem> ItemList { get; } = [];
    public IReadOnlyList<OrderItem> Items => ItemList;

    // Lazy Load zákazníka – mapper předá jen funkci pro načtení.
    private Customer? _customer;
    private Func<Customer>? _customerLoader;
    private int _customerId;

    public int CustomerId => _customer?.Id ?? _customerId;
    public Customer Customer => _customer ??= _customerLoader?.Invoke()
        ?? throw new InvalidOperationException("Zákazník objednávky není dostupný.");

    internal void SetCustomerLoader(int customerId, Func<Customer> loader)
    {
        _customerId = customerId;
        _customerLoader = loader;
    }

    internal Order() { }

    public Order(string number, Customer customer, Address deliveryAddress, string contactPhone, string? note,
        decimal distanceKm, int? createdByEmployeeId)
    {
        if (distanceKm > MaxDistanceKm)
            throw new DomainException($"Adresa je mimo oblast rozvozu (max. {MaxDistanceKm:N0} km, zjištěno {distanceKm:N0} km).");
        Number = number;
        _customer = customer;
        DeliveryAddress = deliveryAddress ?? throw new DomainException("Adresa dodání je povinná.");
        ContactPhone = Customer.NormalizePhone(contactPhone) ?? throw new DomainException("Telefon je povinný.");
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (Note is { Length: > 500 }) throw new DomainException("Poznámka může mít max. 500 znaků.");
        DistanceKm = distanceKm;
        CreatedByEmployeeId = createdByEmployeeId;
        Status = OrderStatus.Prijato;
    }

    public decimal WeightKg => ItemList.Sum(i => i.WeightKg);

    public OrderItem AddItem(Product product, int quantity, LogDimensions? dimensions, DeliveryConfiguration? configuration)
    {
        if (!product.Active) throw new DomainException($"Výrobek {product.Name} se už neprodává.");
        var item = new OrderItem(product, quantity, dimensions, configuration);
        ItemList.Add(item);
        if (WeightKg > MaxWeightKg)
            throw new DomainException($"Objednávka může mít nejvýše {Kg.Format(MaxWeightKg)}.");
        return item;
    }

    /// <summary>Kolik kg kterého výrobku objednávka potřebuje (položky stejného výrobku sečtené).</summary>
    public Dictionary<Product, decimal> RequiredProducts() =>
        ItemList.GroupBy(i => i.Product).ToDictionary(g => g.Key, g => g.Sum(i => i.WeightKg));

    public void SetPricing(Money goods, Money shipping, Money discount)
    {
        GoodsPrice = goods;
        ShippingPrice = shipping;
        Discount = discount;
        TotalPrice = goods.Subtract(discount).Add(shipping);
    }

    /// <summary>UC-01 krok 6 / 3.6 / 3a.5: potvrzení objednávky ve výchozím stavu podle scénáře.</summary>
    public void Confirm(OrderStatus initialStatus, DeliveryEstimate estimate)
    {
        if (ItemList.Count == 0) throw new DomainException("Objednávka musí obsahovat aspoň jednu položku.");
        if (initialStatus is not (OrderStatus.Prijato or OrderStatus.VeVyrobe or OrderStatus.CekaNaMaterial))
            throw new DomainException("Neplatný výchozí stav objednávky.");
        Status = initialStatus;
        EstimatedDelivery = estimate.Date;
        AtRisk = estimate.AtRisk;
    }

    public void MarkInProduction() => ChangeStatus(OrderStatus.VeVyrobe, OrderStatus.CekaNaMaterial);

    /// <summary>UC-14 krok 5: objednávka je připravena, pokud už nečeká na žádnou výrobu.</summary>
    public bool TryMarkReadyForDelivery(int openProductionTasks)
    {
        if (Status != OrderStatus.VeVyrobe || openProductionTasks > 0) return false;
        ChangeStatus(OrderStatus.PripravenoKZavozu, OrderStatus.VeVyrobe);
        return true;
    }

    public void MarkOnTheWay() => ChangeStatus(OrderStatus.NaCeste, OrderStatus.Prijato, OrderStatus.PripravenoKZavozu);
    public void MarkDelivered() => ChangeStatus(OrderStatus.Doruceno, OrderStatus.NaCeste);

    /// <summary>UC-19 alt.: doručení se přesouvá – objednávka se vrací ze trasy.</summary>
    public void ReturnFromRoute(DateOnly newDate)
    {
        ChangeStatus(OrderStatus.PripravenoKZavozu, OrderStatus.NaCeste);
        Reschedule(newDate);
    }

    public void Cancel() => ChangeStatus(OrderStatus.Zruseno,
        OrderStatus.Prijato, OrderStatus.VeVyrobe, OrderStatus.CekaNaMaterial, OrderStatus.PripravenoKZavozu);

    public void MarkAtRisk() { AtRisk = true; MarkUpdated(); }
    public void ClearRisk() { AtRisk = false; MarkUpdated(); }

    public void Reschedule(DateOnly date)
    {
        EstimatedDelivery = date;
        MarkUpdated();
    }

    public bool IsClosed => Status is OrderStatus.Doruceno or OrderStatus.Zruseno;

    private void ChangeStatus(OrderStatus target, params OrderStatus[] allowedFrom)
    {
        EnsureTransition(target, allowedFrom);
        Status = target;
        MarkUpdated();
    }

    private void EnsureTransition(OrderStatus target, OrderStatus[] allowedFrom)
    {
        if (!allowedFrom.Contains(Status))
            throw new DomainException($"Objednávku {Number} nelze převést ze stavu „{Status.Text()}“ do stavu „{target.Text()}“.");
    }
}
