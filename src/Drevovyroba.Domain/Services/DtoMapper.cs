using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Domain.Model;

namespace Drevovyroba.Domain.Services;

/// <summary>Převod doménových objektů na DTO pro UI.</summary>
internal static class DtoMapper
{
    public static ProductDto ToDto(this Product p) => new(p.Id, p.Name, p.Type.ToString(), p.Type.Text(), p.Description, p.SaleUnit,
        p.UnitWeightKg, p.Price.Amount, p.UnitWeightKg > 0 ? (int)Math.Floor(Math.Max(0, p.AvailableKg) / p.UnitWeightKg) : 0,
        p.AvailableKg >= p.UnitWeightKg, p.MaterialNames.ToList());

    public static OrderSummaryDto ToSummary(this Order o) => new(o.Id, o.Number, o.CreatedAt, o.Status.ToString(), o.Status.Text(),
        o.EstimatedDelivery, o.TotalPrice.Amount, o.AtRisk, o.Customer.DisplayName, o.WeightKg);

    public static string? ConfigText(LogDimensions? d, DeliveryConfiguration? c)
    {
        var parts = new List<string>();
        if (d is not null) parts.Add(d.ToString());
        if (c is not null) parts.Add(c.ToString());
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    public static OrderItemDto ToDto(this OrderItem i) => new(i.Product.Name, i.Quantity, i.Product.SaleUnit, i.UnitPrice.Amount,
        i.Subtotal.Amount, i.WeightKg, ConfigText(i.Dimensions, i.Configuration));

    public static MachineDto ToDto(this Machine m) => new(m.Id, m.Code, m.Name, m.ProductionType.ToString(), m.ProductionType.Text(),
        m.CapacityKgPerHour, m.Status.ToString(), m.Status.Text());

    public static ProductionTaskDto ToDto(this ProductionTask t) => new(t.Id, t.Number, t.Product.Name, t.Product.Type.Text(),
        t.Order?.Number, t.PlannedKg, t.ActualKg, t.Priority.Text(), t.Status.ToString(), t.Status.Text(),
        t.Machine is null ? null : $"{t.Machine.Code} {t.Machine.Name}", t.Operator?.DisplayName, t.StartedAt, t.EstimatedEnd,
        string.Join(", ", t.Product.RequiredRawMaterials(t.PlannedKg).Select(kv => $"{kv.Key.Name} {Kg.Format(kv.Value)}")),
        t.Order?.AtRisk ?? false);

    public static SupplyRequestDto ToDto(this SupplyRequest r) => new(r.Id, r.CreatedAt, r.Supplier.Name, r.Status.ToString(), r.Status.Text(),
        string.Join(", ", r.Items.Select(i => $"{i.RawMaterial.Name} {Kg.Format(i.QuantityKg)}")), r.TotalKg);

    public static RouteTaskDto ToDto(this RouteTask t) => t switch
    {
        DeliveryTask d => new RouteTaskDto(t.Id, t.Sequence, "D", t.TypeName, t.PlannedTime, t.Status.ToString(), t.Status.Text(),
            t.Describe(), t.DistanceKm, t.WeightKg, d.Order.Number, d.Order.ContactPhone, [], t.PostponedTo),
        PickupTask p => new RouteTaskDto(t.Id, t.Sequence, "P", t.TypeName, t.PlannedTime, t.Status.ToString(), t.Status.Text(),
            t.Describe(), t.DistanceKm, t.WeightKg, null, p.SupplyRequest.Supplier.Phone,
            p.Lines.Select(l => new PickupLineDto(l.RawMaterial.Id, l.RawMaterial.Name, l.OrderedKg, l.LoadedKg)).ToList(), t.PostponedTo),
        _ => throw new InvalidOperationException()
    };

    public static RouteDto ToDto(this DailyRoute r) => new(r.Id, r.Date, r.Driver.Id, r.Driver.DisplayName, r.Status.ToString(),
        r.Status.Text(), r.LoadKg, r.Tasks.Select(t => t.ToDto()).ToList());

    public static NotificationDto ToDto(this Notification n) => new(n.Id, n.CreatedAt, n.Severity.ToString(), n.Text, n.Read);

    public static AuditDto ToDto(this AuditLog a) => new(a.Timestamp, a.UserId, a.Action, a.Entity, a.EntityId, a.OldValue, a.NewValue);

    public static ProfileDto ToProfile(this Customer c) =>
        new(c.FirstName, c.LastName, c.Email, c.Phone, c.Address?.Street, c.Address?.City, c.Address?.Zip);

    public static CustomerDto ToDto(this Customer c) =>
        new(c.Id, c.DisplayName, c.Email, c.Phone, c.Address?.ToString(), c.IsRegistered);
}
