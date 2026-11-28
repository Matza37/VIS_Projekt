using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Pricing;
using Drevovyroba.Domain.Scheduling;

namespace Drevovyroba.Tests;

/// <summary>Jednotkové testy doménové logiky (bez úložiště).</summary>
public class DomainTests
{
    [Theory]
    [InlineData(5, 0)]
    [InlineData(10, 0)]
    [InlineData(12, 300)]
    [InlineData(44.6, 1125)]
    public void Shipping_is_free_up_to_10_km_then_25_per_km(decimal km, decimal expected) =>
        Assert.Equal(expected, new DistanceShippingStrategy().Calculate(km).Amount);

    [Fact]
    public void Quantity_discount_applies_above_2000_kg_otherwise_special_case()
    {
        Assert.IsType<NoDiscount>(PriceCalculator.DiscountFor(2000));
        var big = new PriceCalculator().Calculate(new Money(10_000), 2500, 5);
        Assert.Equal(500, big.Discount.Amount);
        Assert.Equal(9_500, big.Total.Amount);
    }

    [Fact]
    public void Working_days_skip_weekend()
    {
        var friday = new DateOnly(2026, 12, 4);
        Assert.Equal(new DateOnly(2026, 12, 7), WorkCalendar.NextWorkingDay(friday));
        Assert.Equal(new DateOnly(2026, 12, 9), WorkCalendar.AddWorkingDays(friday, 3));
    }

    [Fact]
    public void Estimate_strategies_differ_by_scenario()
    {
        var monday = new DateOnly(2026, 11, 30);
        var ctx = new EstimateContext
        {
            Today = monday,
            ProductionKg = new Dictionary<ProductType, decimal> { [ProductType.Pellets] = 1500 },
            Capacity = new Dictionary<ProductType, decimal> { [ProductType.Pellets] = 400 },
            MaxSupplierLeadDays = 2
        };
        var est = new DeliveryEstimator();
        Assert.Equal(new DateOnly(2026, 12, 1), est.Estimate(StockScenario.InStock, ctx).Date);
        Assert.Equal(new DateOnly(2026, 12, 2), est.Estimate(StockScenario.ProductionNeeded, ctx).Date);   // 1 den výroby + 1
        Assert.Equal(new DateOnly(2026, 12, 5).AddDays(2), est.Estimate(StockScenario.MaterialNeeded, ctx).Date); // +3 dny dovoz
    }

    [Fact]
    public void Order_rejects_invalid_transition()
    {
        var c = new Customer("Jan", "Test", "t@example.cz", "777000111", null);
        var o = new Order("OBJ-X", c, new Address("A 1", "Ostrava", "70200"), "777000111", null, 12, null);
        Assert.Throws<DomainException>(() => o.MarkDelivered());
    }

    [Fact]
    public void Address_requires_five_digit_zip() =>
        Assert.Throws<DomainException>(() => new Address("Hlavní 1", "Ostrava", "702"));
}
