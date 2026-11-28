using Drevovyroba.Domain.Common;

namespace Drevovyroba.Domain.Model;

public sealed class SupplyRequestItem
{
    public int Id { get; internal set; }
    public RawMaterial RawMaterial { get; internal set; } = null!;
    public decimal QuantityKg { get; internal set; }

    internal SupplyRequestItem() { }

    internal SupplyRequestItem(RawMaterial rawMaterial, decimal quantityKg)
    {
        RawMaterial = rawMaterial;
        QuantityKg = quantityKg;
    }
}

/// <summary>Požadavek na doskladnění surovin u dodavatele (UC-08, UC-01 alt. A, UC-17 alt., UC-20).</summary>
public class SupplyRequest : BaseEntity
{
    public Supplier Supplier { get; internal set; } = null!;
    public SupplyRequestStatus Status { get; internal set; }
    internal List<SupplyRequestItem> ItemList { get; } = [];
    public IReadOnlyList<SupplyRequestItem> Items => ItemList;

    internal SupplyRequest() { }

    public SupplyRequest(Supplier supplier)
    {
        Supplier = supplier;
        Status = SupplyRequestStatus.Navrh;
    }

    public decimal TotalKg => ItemList.Sum(i => i.QuantityKg);
    public bool IsOpen => Status is SupplyRequestStatus.Navrh or SupplyRequestStatus.Potvrzeno or SupplyRequestStatus.Nalozeno;
    public bool Contains(RawMaterial material) => ItemList.Any(i => i.RawMaterial == material);

    /// <summary>Přidá surovinu do návrhu, nebo navýší existující položku.</summary>
    public void AddOrIncrease(RawMaterial material, decimal kg)
    {
        if (Status != SupplyRequestStatus.Navrh) throw new DomainException("Upravovat lze jen návrh požadavku.");
        if (kg <= 0) return;
        var item = ItemList.FirstOrDefault(i => i.RawMaterial == material);
        if (item is null) ItemList.Add(new SupplyRequestItem(material, kg));
        else item.QuantityKg += kg;
        MarkUpdated();
    }

    public void Confirm() => Change(SupplyRequestStatus.Potvrzeno, SupplyRequestStatus.Navrh);
    public void MarkLoaded() => Change(SupplyRequestStatus.Nalozeno, SupplyRequestStatus.Potvrzeno);
    public void MarkStocked() => Change(SupplyRequestStatus.Naskladneno, SupplyRequestStatus.Nalozeno);
    public void Cancel() => Change(SupplyRequestStatus.Zruseno, SupplyRequestStatus.Navrh, SupplyRequestStatus.Potvrzeno);

    public string Describe() =>
        $"{Supplier.Name}: " + string.Join(", ", ItemList.Select(i => $"{i.RawMaterial.Name} {Kg.Format(i.QuantityKg)}"));

    private void Change(SupplyRequestStatus target, params SupplyRequestStatus[] from)
    {
        if (!from.Contains(Status))
            throw new DomainException($"Požadavek #{Id} nelze převést ze stavu „{Status.Text()}“ do „{target.Text()}“.");
        Status = target;
        MarkUpdated();
    }
}
