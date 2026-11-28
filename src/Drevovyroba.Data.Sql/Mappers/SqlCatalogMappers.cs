using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Data.Sql.Mappers;

internal sealed class SqlSupplierMapper(SqlUnitOfWork uow) : SqlMapperBase<Supplier>(uow), ISupplierRepository
{
    protected override string SelectSql => "SELECT * FROM suppliers";

    protected override Supplier Map(Row r)
    {
        var s = new Supplier
        {
            Name = r.Str("name"), Address = SqlCustomerMapper.Addr(r), Phone = r.StrN("phone"),
            DistanceKm = r.Dec("distance_km"), LeadTimeDays = r.Int("lead_time_days")
        };
        SetTimestamps(s, r);
        return s;
    }

    public override IEnumerable<TableRow> ToRows(Supplier s)
    {
        yield return Row("suppliers", s).Set("name", s.Name).Set("street", s.Address?.Street).Set("city", s.Address?.City)
            .Set("zip", s.Address?.Zip).Set("phone", s.Phone).Set("distance_km", s.DistanceKm).Set("lead_time_days", s.LeadTimeDays)
            .Set("created_at", s.CreatedAt).Set("updated_at", s.UpdatedAt);
    }
}

internal sealed class SqlRawMaterialMapper(SqlUnitOfWork uow) : SqlMapperBase<RawMaterial>(uow), IRawMaterialRepository
{
    protected override string SelectSql => "SELECT * FROM raw_materials";

    protected override RawMaterial Map(Row r)
    {
        var m = new RawMaterial
        {
            Name = r.Str("name"), StockKg = r.Dec("stock_kg"), ReservedKg = r.Dec("reserved_kg"), MinStockKg = r.Dec("min_stock_kg"),
            DefaultSupplier = r.IntN("default_supplier_id") is { } sid ? Uow.Suppliers.GetById(sid) : null
        };
        SetTimestamps(m, r);
        return m;
    }

    public override IEnumerable<TableRow> ToRows(RawMaterial m)
    {
        yield return Row("raw_materials", m).Set("name", m.Name).Set("stock_kg", m.StockKg).Set("reserved_kg", m.ReservedKg)
            .Set("min_stock_kg", m.MinStockKg).Set("default_supplier_id", Fk(m.DefaultSupplier))
            .Set("created_at", m.CreatedAt).Set("updated_at", m.UpdatedAt);
    }
}

/// <summary>Mapper výrobků. Receptura (product_materials, Association Table Mapping) se načítá líně (Lazy Load).</summary>
internal sealed class SqlProductMapper(SqlUnitOfWork uow) : SqlMapperBase<Product>(uow), IProductRepository
{
    protected override string SelectSql => "SELECT * FROM products";

    protected override Product Map(Row r)
    {
        var p = new Product
        {
            Name = r.Str("name"), Type = r.Enum<ProductType>("type"), Description = r.StrN("description"), SaleUnit = r.Str("sale_unit"),
            UnitWeightKg = r.Dec("unit_weight_kg"), Price = new Money(r.Dec("price")), StockKg = r.Dec("stock_kg"),
            ReservedKg = r.Dec("reserved_kg"), MinStockKg = r.Dec("min_stock_kg"), Active = r.Bool("active")
        };
        SetTimestamps(p, r);
        var id = r.Int("id");
        p.SetRecipeLoader(() => LoadRecipe(id));
        return p;
    }

    private IEnumerable<RecipeItem> LoadRecipe(int productId) =>
        Uow.Query("SELECT raw_material_id, share_percent FROM product_materials WHERE product_id = @id ORDER BY raw_material_id", P("id", productId))
            .Select(r => new RecipeItem(Uow.RawMaterials.GetById(r.Int("raw_material_id"))!, r.Dec("share_percent")))
            .ToList();

    public override IEnumerable<TableRow> ToRows(Product p)
    {
        yield return Row("products", p).Set("name", p.Name).Set("type", p.Type.ToString()).Set("description", p.Description)
            .Set("sale_unit", p.SaleUnit).Set("unit_weight_kg", p.UnitWeightKg).Set("price", p.Price.Amount).Set("stock_kg", p.StockKg)
            .Set("reserved_kg", p.ReservedKg).Set("min_stock_kg", p.MinStockKg).Set("active", p.Active)
            .Set("created_at", p.CreatedAt).Set("updated_at", p.UpdatedAt);
        if (p.IsRecipeLoaded) // InsertOnly: vloží se jen s novým výrobkem
            foreach (var item in p.Recipe)
                yield return new TableRow("product_materials") { InsertOnly = true }
                    .Set("product_id", Fk(p)).Set("raw_material_id", Fk(item.RawMaterial)).Set("share_percent", item.SharePercent);
    }

    public IReadOnlyList<Product> GetActive() => Find("WHERE active = true");

    public IReadOnlyList<Product> GetForUpdate(IEnumerable<int> ids) =>
        FindSql($"{SelectSql} WHERE id = ANY(@ids) ORDER BY id FOR UPDATE", P("ids", ids.ToArray()));
}
