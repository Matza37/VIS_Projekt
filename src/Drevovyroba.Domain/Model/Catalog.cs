using Drevovyroba.Domain.Common;

namespace Drevovyroba.Domain.Model;

public class Supplier : BaseEntity
{
    public string Name { get; internal set; } = "";
    public Address? Address { get; internal set; }
    public string? Phone { get; internal set; }
    public decimal DistanceKm { get; internal set; }
    public int LeadTimeDays { get; internal set; }

    internal Supplier() { }

    public Supplier(string name, Address? address, string? phone, decimal distanceKm, int leadTimeDays)
    {
        Name = name;
        Address = address;
        Phone = phone;
        DistanceKm = distanceKm;
        LeadTimeDays = leadTimeDays;
    }
}

/// <summary>Surovina (smrk, buk, dub) – sklad v kg.</summary>
public class RawMaterial : BaseEntity
{
    public string Name { get; internal set; } = "";
    public decimal StockKg { get; internal set; }
    public decimal ReservedKg { get; internal set; }
    public decimal MinStockKg { get; internal set; }
    public Supplier? DefaultSupplier { get; internal set; }

    internal RawMaterial() { }

    public RawMaterial(string name, decimal stockKg, decimal minStockKg, Supplier? defaultSupplier)
    {
        Name = name;
        StockKg = stockKg;
        MinStockKg = minStockKg;
        DefaultSupplier = defaultSupplier;
    }

    /// <summary>Volné množství = sklad − rezervace.</summary>
    public decimal AvailableKg => StockKg - ReservedKg;
    public bool IsBelowMinimum() => AvailableKg < MinStockKg;

    /// <summary>UC-13: rezervace suroviny pro zahájenou výrobu.</summary>
    public void Reserve(decimal kg)
    {
        if (kg <= 0) return;
        if (kg > AvailableKg)
            throw new DomainException($"Nedostatek suroviny {Name}: potřeba {Kg.Format(kg)}, volně {Kg.Format(AvailableKg)}.");
        ReservedKg += kg;
        MarkUpdated();
    }

    public void ReleaseReservation(decimal kg)
    {
        ReservedKg = Math.Max(0, ReservedKg - kg);
        MarkUpdated();
    }

    /// <summary>UC-14: odpis rezervované suroviny po dokončení výroby.</summary>
    public void ConsumeReserved(decimal kg)
    {
        var consumed = Math.Min(kg, ReservedKg);
        ReservedKg -= consumed;
        StockKg = Math.Max(0, StockKg - consumed);
        MarkUpdated();
    }

    /// <summary>UC-22: naskladnění dovezené suroviny.</summary>
    public void Receive(decimal kg)
    {
        if (kg < 0) throw new DomainException("Naskladňované množství nesmí být záporné.");
        StockKg += kg;
        MarkUpdated();
    }

    /// <summary>UC-05: ruční korekce skladu.</summary>
    public void AdjustStock(decimal newStockKg)
    {
        if (newStockKg < ReservedKg)
            throw new DomainException($"Sklad nesmí klesnout pod rezervované množství ({Kg.Format(ReservedKg)}).");
        StockKg = newStockKg;
        MarkUpdated();
    }
}

/// <summary>Položka receptury: podíl suroviny ve výrobku (Association Table Mapping product_materials).</summary>
public sealed class RecipeItem(RawMaterial rawMaterial, decimal sharePercent)
{
    public RawMaterial RawMaterial { get; } = rawMaterial;
    public decimal SharePercent { get; } = sharePercent;
}

/// <summary>Výrobek v katalogu. Sklad je v kg, prodává se v prodejních jednotkách.</summary>
public class Product : BaseEntity
{
    public string Name { get; internal set; } = "";
    public ProductType Type { get; internal set; }
    public string? Description { get; internal set; }
    public string SaleUnit { get; internal set; } = "";
    public decimal UnitWeightKg { get; internal set; }
    public Money Price { get; internal set; } = Money.Zero;
    public decimal StockKg { get; internal set; }
    public decimal ReservedKg { get; internal set; }
    public decimal MinStockKg { get; internal set; }
    public bool Active { get; internal set; } = true;

    // Lazy Load (virtual proxy): receptura se načte až při prvním přístupu.
    private List<RecipeItem>? _recipe;
    private Func<IEnumerable<RecipeItem>>? _recipeLoader;

    internal Product() { }

    public Product(string name, ProductType type, string? description, string saleUnit, decimal unitWeightKg, Money price,
        decimal stockKg, decimal minStockKg)
    {
        Name = name;
        Type = type;
        Description = description;
        SaleUnit = saleUnit;
        UnitWeightKg = unitWeightKg;
        Price = price;
        StockKg = stockKg;
        MinStockKg = minStockKg;
        _recipe = [];
    }

    public IReadOnlyList<RecipeItem> Recipe => _recipe ??= _recipeLoader?.Invoke().ToList() ?? [];
    public bool IsRecipeLoaded => _recipe is not null;

    internal void SetRecipeLoader(Func<IEnumerable<RecipeItem>> loader)
    {
        _recipe = null;
        _recipeLoader = loader;
    }

    public void AddRecipeItem(RawMaterial material, decimal sharePercent)
    {
        _recipe ??= Recipe.ToList();
        _recipe.Add(new RecipeItem(material, sharePercent));
    }

    public decimal AvailableKg => StockKg - ReservedKg;
    public bool IsBelowMinimum() => AvailableKg < MinStockKg;
    public decimal WeightOf(int quantity) => quantity * UnitWeightKg;

    public void Reserve(decimal kg)
    {
        if (kg <= 0) return;
        if (kg > AvailableKg)
            throw new DomainException($"Výrobek {Name} není v požadovaném množství volně skladem.");
        ReservedKg += kg;
        MarkUpdated();
    }

    public void ReleaseReservation(decimal kg)
    {
        ReservedKg = Math.Max(0, ReservedKg - kg);
        MarkUpdated();
    }

    public void AddStock(decimal kg)
    {
        if (kg < 0) throw new DomainException("Naskladňované množství nesmí být záporné.");
        StockKg += kg;
        MarkUpdated();
    }

    /// <summary>UC-18: vyskladnění rezervovaného zboží při doručení.</summary>
    public void ShipReserved(decimal kg)
    {
        var shipped = Math.Min(kg, ReservedKg);
        ReservedKg -= shipped;
        StockKg = Math.Max(0, StockKg - shipped);
        MarkUpdated();
    }

    public void AdjustStock(decimal newStockKg)
    {
        if (newStockKg < ReservedKg)
            throw new DomainException($"Sklad nesmí klesnout pod rezervované množství ({Kg.Format(ReservedKg)}).");
        StockKg = newStockKg;
        MarkUpdated();
    }

    /// <summary>Kolik které suroviny je potřeba na výrobu daného množství (výtěžnost 1 kg → 1 kg).</summary>
    public Dictionary<RawMaterial, decimal> RequiredRawMaterials(decimal kg) =>
        Recipe.ToDictionary(r => r.RawMaterial, r => decimal.Round(kg * r.SharePercent / 100m, 1));

    public IEnumerable<string> MaterialNames => Recipe.Select(r => r.RawMaterial.Name);
}
