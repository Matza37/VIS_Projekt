using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Model;

namespace Drevovyroba.Domain.Scheduling;

public enum StockScenario { InStock, ProductionNeeded, MaterialNeeded }

public sealed record ProductShortage(Product Product, decimal RequiredKg, decimal AvailableKg)
{
    public decimal MissingKg => Math.Max(0, RequiredKg - Math.Max(0, AvailableKg));
    public decimal ReservableKg => Math.Min(RequiredKg, Math.Max(0, AvailableKg));
}

public sealed record MaterialShortage(RawMaterial Material, decimal RequiredKg, decimal FreeKg)
{
    public decimal MissingKg => Math.Max(0, RequiredKg - Math.Max(0, FreeKg));
}

public sealed record StockCheckResult(
    StockScenario Scenario,
    IReadOnlyList<ProductShortage> Products,
    IReadOnlyList<MaterialShortage> Materials)
{
    public IEnumerable<ProductShortage> MissingProducts => Products.Where(p => p.MissingKg > 0);
    public IEnumerable<MaterialShortage> MissingMaterials => Materials.Where(m => m.MissingKg > 0);
}

public static class Inventory
{
    public static StockCheckResult CheckProducts(IReadOnlyDictionary<Product, decimal> requiredKg,
        IReadOnlyDictionary<RawMaterial, decimal> queuedDemand)
    {
        var products = requiredKg.Select(kv => new ProductShortage(kv.Key, kv.Value, kv.Key.AvailableKg)).ToList();
        if (products.All(p => p.MissingKg == 0))
            return new StockCheckResult(StockScenario.InStock, products, []);

        var rawNeed = new Dictionary<RawMaterial, decimal>();
        foreach (var p in products.Where(p => p.MissingKg > 0))
            foreach (var (material, kg) in p.Product.RequiredRawMaterials(p.MissingKg))
                rawNeed[material] = rawNeed.GetValueOrDefault(material) + kg;

        var materials = rawNeed.Select(kv => new MaterialShortage(kv.Key, kv.Value,
            kv.Key.AvailableKg - queuedDemand.GetValueOrDefault(kv.Key))).ToList();
        var scenario = materials.Any(m => m.MissingKg > 0) ? StockScenario.MaterialNeeded : StockScenario.ProductionNeeded;
        return new StockCheckResult(scenario, products, materials);
    }

    public static Dictionary<RawMaterial, decimal> QueuedDemand(IEnumerable<ProductionTask> tasks)
    {
        var demand = new Dictionary<RawMaterial, decimal>();
        foreach (var t in tasks.Where(t => t.Status == ProductionStatus.VeFronte))
            foreach (var (m, kg) in t.Product.RequiredRawMaterials(t.PlannedKg))
                demand[m] = demand.GetValueOrDefault(m) + kg;
        return demand;
    }

    public static decimal ProposedOrderKg(MaterialShortage s) => Kg.CeilTo100(s.MissingKg + s.Material.MinStockKg);
}

public sealed class EstimateContext
{
    public required DateOnly Today { get; init; }
    public IReadOnlyDictionary<ProductType, decimal> ProductionKg { get; init; } = new Dictionary<ProductType, decimal>();
    public IReadOnlyDictionary<ProductType, decimal> QueueKg { get; init; } = new Dictionary<ProductType, decimal>();
    public IReadOnlyDictionary<ProductType, decimal> Capacity { get; init; } = new Dictionary<ProductType, decimal>();
    public IReadOnlySet<ProductType> BrokenTypes { get; init; } = new HashSet<ProductType>();
    public int MaxSupplierLeadDays { get; init; }

    public bool AffectedByBreakdown => ProductionKg.Keys.Any(BrokenTypes.Contains);

    public int ProductionDays()
    {
        decimal hours = 0;
        var queueDays = 0;
        foreach (var (type, kg) in ProductionKg)
        {
            var cap = Capacity.GetValueOrDefault(type);
            if (cap <= 0) throw new DomainException($"Pro {type.Text().ToLower()} není k dispozici žádný stroj.");
            hours += kg / cap;
            var q = (int)Math.Ceiling(QueueKg.GetValueOrDefault(type) / cap / WorkingHours.ProductionHoursPerDay);
            queueDays = Math.Max(queueDays, q);
        }
        return Math.Max(1, (int)Math.Ceiling(hours / WorkingHours.ProductionHoursPerDay)) + queueDays;
    }
}

public interface IDeliveryEstimateStrategy
{
    StockScenario Scenario { get; }
    DeliveryEstimate Estimate(EstimateContext context);
}

public sealed class InStockEstimate : IDeliveryEstimateStrategy
{
    public StockScenario Scenario => StockScenario.InStock;
    public DeliveryEstimate Estimate(EstimateContext c) =>
        new(WorkCalendar.NextWorkingDay(c.Today), "vše skladem – termín tvoří jen dovoz");
}

public sealed class ProductionNeededEstimate : IDeliveryEstimateStrategy
{
    public StockScenario Scenario => StockScenario.ProductionNeeded;
    public DeliveryEstimate Estimate(EstimateContext c)
    {
        var days = c.ProductionDays();
        return new DeliveryEstimate(WorkCalendar.AddWorkingDays(c.Today, days + 1),
            c.AffectedByBreakdown ? "nutná výroba – stroj je v poruše, termín se upřesňuje" : $"nutná výroba ({days} prac. dny) a dovoz",
            c.AffectedByBreakdown);
    }
}

public sealed class MaterialNeededEstimate : IDeliveryEstimateStrategy
{
    public StockScenario Scenario => StockScenario.MaterialNeeded;
    public DeliveryEstimate Estimate(EstimateContext c)
    {
        var supplyDays = c.MaxSupplierLeadDays + 1;
        var days = c.ProductionDays();
        return new DeliveryEstimate(WorkCalendar.AddWorkingDays(c.Today, supplyDays + days + 1),
            c.AffectedByBreakdown
                ? "nutný dovoz suroviny a výroba – stroj je v poruše, termín se upřesňuje"
                : $"nutný dovoz suroviny ({supplyDays} prac. dny) a výroba ({days} prac. dny)",
            c.AffectedByBreakdown);
    }
}

public sealed class DeliveryEstimator
{
    private readonly Dictionary<StockScenario, IDeliveryEstimateStrategy> _strategies;

    public DeliveryEstimator() : this([new InStockEstimate(), new ProductionNeededEstimate(), new MaterialNeededEstimate()]) { }

    public DeliveryEstimator(IEnumerable<IDeliveryEstimateStrategy> strategies) =>
        _strategies = strategies.ToDictionary(s => s.Scenario);

    public DeliveryEstimate Estimate(StockScenario scenario, EstimateContext context) => _strategies[scenario].Estimate(context);

    public static string ScenarioText(StockScenario s) => s switch
    {
        StockScenario.InStock => "Vše skladem",
        StockScenario.ProductionNeeded => "Nutná výroba",
        _ => "Nutný dovoz suroviny a výroba"
    };
}
