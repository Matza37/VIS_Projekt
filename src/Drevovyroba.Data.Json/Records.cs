namespace Drevovyroba.Data.Json;

// DTO záznamy JSON souborů – jeden soubor na tabulku, stejné sloupce jako v SQL (camelCase).

public interface IJsonRecord
{
    int Id { get; set; }
}

public sealed class UserAccountRecord : IJsonRecord
{
    public int Id { get; set; }
    public string? Login { get; set; }
    public string? PasswordHash { get; set; }
    public string? PasswordSalt { get; set; }
    public string Role { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class CustomerRecord : IJsonRecord
{
    public int Id { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public string? Street { get; set; }
    public string? City { get; set; }
    public string? Zip { get; set; }
}

public sealed class EmployeeRecord : IJsonRecord
{
    public int Id { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string? Phone { get; set; }
    public bool Active { get; set; }
}

public sealed class SupplierRecord : IJsonRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Street { get; set; }
    public string? City { get; set; }
    public string? Zip { get; set; }
    public string? Phone { get; set; }
    public decimal DistanceKm { get; set; }
    public int LeadTimeDays { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class RawMaterialRecord : IJsonRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal StockKg { get; set; }
    public decimal ReservedKg { get; set; }
    public decimal MinStockKg { get; set; }
    public int? DefaultSupplierId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class ProductRecord : IJsonRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string? Description { get; set; }
    public string SaleUnit { get; set; } = "";
    public decimal UnitWeightKg { get; set; }
    public decimal Price { get; set; }
    public decimal StockKg { get; set; }
    public decimal ReservedKg { get; set; }
    public decimal MinStockKg { get; set; }
    public bool Active { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Asociační tabulka receptury (bez vlastního id).</summary>
public sealed class ProductMaterialRecord : IJsonRecord
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public int RawMaterialId { get; set; }
    public decimal SharePercent { get; set; }
}

public sealed class OrderRecord : IJsonRecord
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public int CustomerId { get; set; }
    public string Status { get; set; } = "";
    public decimal DistanceKm { get; set; }
    public DateOnly EstimatedDelivery { get; set; }
    public string DeliveryStreet { get; set; } = "";
    public string DeliveryCity { get; set; } = "";
    public string DeliveryZip { get; set; } = "";
    public string ContactPhone { get; set; } = "";
    public string? Note { get; set; }
    public decimal GoodsPrice { get; set; }
    public decimal ShippingPrice { get; set; }
    public decimal Discount { get; set; }
    public decimal TotalPrice { get; set; }
    public bool AtRisk { get; set; }
    public int? CreatedByEmployeeId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class OrderItemRecord : IJsonRecord
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int ProductId { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public int? LogLengthCm { get; set; }
    public int? LogMaxSplitWidthCm { get; set; }
    /// <summary>Serialized LOB – vnořený JSON objekt.</summary>
    public DeliveryConfigurationRecord? DeliveryConfiguration { get; set; }
}

public sealed class DeliveryConfigurationRecord
{
    public string Packaging { get; set; } = "";
    public int? MaxMoisturePercent { get; set; }
    public string? UnloadingNote { get; set; }
}

public sealed class MachineRecord : IJsonRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string ProductionType { get; set; } = "";
    public decimal CapacityKgPerHour { get; set; }
    public string Status { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class ProductionTaskRecord : IJsonRecord
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public int ProductId { get; set; }
    public int? OrderId { get; set; }
    public decimal PlannedKg { get; set; }
    public decimal? ActualKg { get; set; }
    public string Priority { get; set; } = "";
    public string Status { get; set; } = "";
    public int? MachineId { get; set; }
    public int? OperatorId { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? EstimatedEnd { get; set; }
    public DateTime? FinishedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class FaultLogRecord : IJsonRecord
{
    public int Id { get; set; }
    public int MachineId { get; set; }
    public int? ProductionTaskId { get; set; }
    public string FaultType { get; set; } = "";
    public int? DelayMinutes { get; set; }
    public string? Description { get; set; }
    public int? ReportedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class SupplyRequestRecord : IJsonRecord
{
    public int Id { get; set; }
    public int SupplierId { get; set; }
    public string Status { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class SupplyRequestItemRecord : IJsonRecord
{
    public int Id { get; set; }
    public int SupplyRequestId { get; set; }
    public int RawMaterialId { get; set; }
    public decimal QuantityKg { get; set; }
}

public sealed class DailyRouteRecord : IJsonRecord
{
    public int Id { get; set; }
    public DateOnly RouteDate { get; set; }
    public int DriverId { get; set; }
    public string Status { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Single Table Inheritance – taskType "D" (rozvoz) / "P" (vyzvednutí).</summary>
public sealed class RouteTaskRecord : IJsonRecord
{
    public int Id { get; set; }
    public int DailyRouteId { get; set; }
    public string TaskType { get; set; } = "";
    public int Sequence { get; set; }
    public DateTime? PlannedTime { get; set; }
    public decimal DistanceKm { get; set; }
    public string Status { get; set; } = "";
    public int? OrderId { get; set; }
    public int? SupplyRequestId { get; set; }
    public DateOnly? PostponedTo { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class PickupTaskLineRecord : IJsonRecord
{
    public int Id { get; set; }
    public int RouteTaskId { get; set; }
    public int RawMaterialId { get; set; }
    public decimal OrderedKg { get; set; }
    public decimal? LoadedKg { get; set; }
}

public sealed class NotificationRecord : IJsonRecord
{
    public int Id { get; set; }
    public int? RecipientId { get; set; }
    public string Severity { get; set; } = "";
    public string Text { get; set; } = "";
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class CommunicationLogRecord : IJsonRecord
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int? OrderId { get; set; }
    public string Channel { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime SentAt { get; set; }
}

public sealed class AuditLogRecord : IJsonRecord
{
    public int Id { get; set; }
    public int? UserId { get; set; }
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public int? EntityId { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public DateTime Timestamp { get; set; }
}
