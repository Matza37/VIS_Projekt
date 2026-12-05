using Drevovyroba.Domain.Common;

namespace Drevovyroba.Domain.Pricing;

public interface IShippingPriceStrategy
{
    Money Calculate(decimal distanceKm);
    string Description { get; }
}

public sealed class DistanceShippingStrategy : IShippingPriceStrategy
{
    public const decimal FreeKm = 10m;
    public const decimal PricePerKm = 25m;

    public Money Calculate(decimal distanceKm) =>
        distanceKm <= FreeKm ? Money.Zero : new Money(Math.Round(distanceKm, MidpointRounding.AwayFromZero) * PricePerKm);

    public string Description => $"zdarma do {FreeKm:N0} km, jinak {PricePerKm:N0} Kč/km";
}

public interface IDiscountPolicy
{
    string Name { get; }
    Money Calculate(Money goods);
}

public sealed class QuantityDiscount : IDiscountPolicy
{
    public const decimal ThresholdKg = 2_000m;
    public const decimal Percent = 5m;
    public string Name => $"Množstevní sleva {Percent:N0} % (nad {ThresholdKg:N0} kg)";
    public Money Calculate(Money goods) => goods.Percent(Percent);
}

public sealed class NoDiscount : IDiscountPolicy
{
    public static readonly NoDiscount Instance = new();
    private NoDiscount() { }
    public string Name => "Bez slevy";
    public Money Calculate(Money goods) => Money.Zero;
}

public sealed record PriceBreakdown(Money Goods, Money Shipping, Money Discount, string DiscountName)
{
    public Money Total => Goods.Subtract(Discount).Add(Shipping);
}

public sealed class PriceCalculator(IShippingPriceStrategy shipping)
{
    public PriceCalculator() : this(new DistanceShippingStrategy()) { }

    public static IDiscountPolicy DiscountFor(decimal weightKg) =>
        weightKg > QuantityDiscount.ThresholdKg ? new QuantityDiscount() : NoDiscount.Instance;

    public PriceBreakdown Calculate(Money goods, decimal weightKg, decimal distanceKm)
    {
        var policy = DiscountFor(weightKg);
        return new PriceBreakdown(goods, shipping.Calculate(distanceKm), policy.Calculate(goods), policy.Name);
    }
}
