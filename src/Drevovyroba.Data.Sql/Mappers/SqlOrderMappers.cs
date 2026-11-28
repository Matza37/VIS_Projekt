using System.Text.Json.Nodes;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Data.Sql.Mappers;

/// <summary>
/// Mapper agregátu Objednávka: orders + order_items (Dependent Mapping).
/// Adresa = Embedded Value (delivery_*), rozměry polen = Embedded Value (log_*),
/// konfigurace dodání = Serialized LOB (jsonb). Zákazník se načítá líně (Lazy Load).
/// </summary>
internal sealed class SqlOrderMapper(SqlUnitOfWork uow) : SqlMapperBase<Order>(uow), IOrderRepository
{
    protected override string SelectSql => "SELECT * FROM orders";

    protected override Order Map(Row r)
    {
        var o = new Order
        {
            Number = r.Str("number"), Status = r.Enum<OrderStatus>("status"), DistanceKm = r.DecN("distance_km") ?? 0,
            EstimatedDelivery = r.Date("estimated_delivery"), DeliveryAddress = SqlCustomerMapper.Addr(r, "delivery_")!,
            ContactPhone = r.Str("contact_phone"), Note = r.StrN("note"),
            GoodsPrice = new Money(r.DecN("goods_price") ?? 0), ShippingPrice = new Money(r.DecN("shipping_price") ?? 0),
            Discount = new Money(r.DecN("discount") ?? 0), TotalPrice = new Money(r.DecN("total_price") ?? 0),
            AtRisk = r.Bool("at_risk"), CreatedByEmployeeId = r.IntN("created_by_employee_id")
        };
        SetTimestamps(o, r);
        var customerId = r.Int("customer_id");
        o.SetCustomerLoader(customerId, () => Uow.Customers.GetById(customerId)!);
        return o;
    }

    protected override void LoadDependents(IReadOnlyList<Order> orders)
    {
        var rows = Uow.Query("SELECT * FROM order_items WHERE order_id = ANY(@ids) ORDER BY id", P("ids", orders.Select(o => o.Id).ToArray()));
        foreach (var r in rows)
        {
            var order = orders.First(o => o.Id == r.Int("order_id"));
            order.ItemList.Add(new OrderItem
            {
                Id = r.Int("id"),
                Product = Uow.Products.GetById(r.Int("product_id"))!,
                Quantity = r.Int("quantity"),
                UnitPrice = new Money(r.Dec("unit_price")),
                Dimensions = r.IntN("log_length_cm") is { } len ? new LogDimensions(len, r.IntN("log_max_split_width_cm") ?? 15) : null,
                Configuration = ConfigFromJson(r.StrN("delivery_configuration"))
            });
        }
    }

    public override IEnumerable<TableRow> ToRows(Order o)
    {
        yield return Row("orders", o).Set("number", o.Number).Set("customer_id", (Func<object?>)(() => o.CustomerId)).Set("status", o.Status.ToString())
            .Set("distance_km", o.DistanceKm).Set("estimated_delivery", o.EstimatedDelivery)
            .Set("delivery_street", o.DeliveryAddress.Street).Set("delivery_city", o.DeliveryAddress.City).Set("delivery_zip", o.DeliveryAddress.Zip)
            .Set("contact_phone", o.ContactPhone).Set("note", o.Note).Set("goods_price", o.GoodsPrice.Amount)
            .Set("shipping_price", o.ShippingPrice.Amount).Set("discount", o.Discount.Amount).Set("total_price", o.TotalPrice.Amount)
            .Set("at_risk", o.AtRisk).Set("created_by_employee_id", o.CreatedByEmployeeId)
            .Set("created_at", o.CreatedAt).Set("updated_at", o.UpdatedAt);
        foreach (var i in o.ItemList)
            yield return new TableRow("order_items", id => i.Id = id).Set("id", (Func<object?>)(() => i.Id))
                .Set("order_id", Fk(o)).Set("product_id", Fk(i.Product)).Set("quantity", i.Quantity).Set("unit_price", i.UnitPrice.Amount)
                .Set("log_length_cm", i.Dimensions?.LengthCm).Set("log_max_split_width_cm", i.Dimensions?.MaxSplitWidthCm)
                .Set("delivery_configuration", new JsonbValue(ConfigToJson(i.Configuration)));
    }

    // Serialized LOB – konfigurace dodání jako JSON
    internal static string? ConfigToJson(DeliveryConfiguration? c) => c is null ? null : new JsonObject
    {
        ["packaging"] = c.Packaging.ToString(),
        ["maxMoisturePercent"] = c.MaxMoisturePercent,
        ["unloadingNote"] = c.UnloadingNote
    }.ToJsonString();

    internal static DeliveryConfiguration? ConfigFromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || JsonNode.Parse(json) is not JsonObject o) return null;
        return new DeliveryConfiguration(Enum.Parse<PackagingType>((string)o["packaging"]!),
            (int?)o["maxMoisturePercent"], (string?)o["unloadingNote"]);
    }

    public Order? GetByNumber(string number) => Find("WHERE number = @n", P("n", number)).FirstOrDefault();
    public IReadOnlyList<Order> GetByCustomer(int customerId) => Find("WHERE customer_id = @c", P("c", customerId));
    public IReadOnlyList<Order> GetByStatus(params OrderStatus[] statuses) =>
        Find("WHERE status = ANY(@s)", P("s", statuses.Select(s => s.ToString()).ToArray()));
}
