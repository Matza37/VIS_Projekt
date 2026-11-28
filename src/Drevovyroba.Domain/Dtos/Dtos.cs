namespace Drevovyroba.Domain.Dtos;

// DTO – přenos dat mezi prezentační vrstvou (web, konzole) a fasádami BL.
// UI nikdy nedostane doménový objekt.

/// <summary>Výsledek akce včetně výpisu „Změny v úložišti“ (stav systému po ukončení UC).</summary>
public sealed record OperationResult(string Message, IReadOnlyList<string> Changes, IReadOnlyList<string> Warnings)
{
    public static OperationResult Ok(string message, IReadOnlyList<string> changes, params string[] warnings) => new(message, changes, warnings);
}

public sealed record RegisterCustomerDto(string FirstName, string LastName, string Email, string? Phone,
    string? Street, string? City, string? Zip, string Password);

public sealed record LoginDto(string Login, string Password);

public sealed record ProductFilter(string? Search = null, string? Type = null, string? Material = null,
    decimal? PriceFrom = null, decimal? PriceTo = null);

public sealed record ProductDto(int Id, string Name, string Type, string TypeText, string? Description, string SaleUnit,
    decimal UnitWeightKg, decimal Price, int AvailableUnits, bool InStock, IReadOnlyList<string> Materials);

public sealed record QuoteItemDto(int ProductId, int Quantity, int? LogLengthCm = null, int? MaxSplitWidthCm = null,
    string? Packaging = null, int? MaxMoisturePercent = null, string? UnloadingNote = null);

public sealed record QuoteRequestDto(IReadOnlyList<QuoteItemDto> Items, string Street, string City, string Zip,
    string Phone, string? Note = null, int? CustomerId = null);

public sealed record QuoteLineDto(string ProductName, int Quantity, string SaleUnit, decimal UnitPrice, decimal Subtotal,
    decimal WeightKg, string Availability, string? Configuration);

public sealed record OrderQuoteDto(Guid QuoteId, string Scenario, string ScenarioText, string Reason, DateOnly EstimatedDelivery,
    decimal DistanceKm, int DriveMinutes, IReadOnlyList<QuoteLineDto> Lines, decimal GoodsPrice, decimal ShippingPrice,
    decimal Discount, string DiscountName, decimal TotalPrice, decimal TotalWeightKg, IReadOnlyList<string> Notes, bool AtRisk,
    string DeliveryAddress, string DistanceSource);

public sealed record PlaceOrderDto(Guid QuoteId);

public sealed record OrderPlacedDto(int OrderId, string Number, string Status, string StatusText, DateOnly EstimatedDelivery,
    decimal TotalPrice, IReadOnlyList<string> Changes, IReadOnlyList<string> Notes);

public sealed record OrderSummaryDto(int Id, string Number, DateTime CreatedAt, string Status, string StatusText,
    DateOnly EstimatedDelivery, decimal TotalPrice, bool AtRisk, string CustomerName, decimal WeightKg);

public sealed record OrderItemDto(string ProductName, int Quantity, string SaleUnit, decimal UnitPrice, decimal Subtotal,
    decimal WeightKg, string? Configuration);

public sealed record MessageDto(DateTime SentAt, string Channel, string Text);

public sealed record OrderDetailDto(OrderSummaryDto Summary, string DeliveryAddress, string ContactPhone, string? Note,
    decimal DistanceKm, decimal GoodsPrice, decimal ShippingPrice, decimal Discount, IReadOnlyList<OrderItemDto> Items,
    IReadOnlyList<MessageDto> Messages, IReadOnlyList<string> ProductionInfo, string DeliveryText);

public sealed record ProfileDto(string FirstName, string LastName, string Email, string? Phone, string? Street, string? City, string? Zip);

public sealed record CustomerDto(int Id, string Name, string Email, string? Phone, string? Address, bool Registered);

public sealed record StockRowDto(string Kind, int Id, string Name, decimal StockKg, decimal ReservedKg, decimal AvailableKg,
    decimal ExpectedKg, decimal MinStockKg, bool BelowMinimum);

public sealed record MachineDto(int Id, string Code, string Name, string Type, string TypeText, decimal CapacityKgPerHour,
    string Status, string StatusText);

public sealed record ProductionTaskDto(int Id, string Number, string ProductName, string ProductTypeText, string? OrderNumber,
    decimal PlannedKg, decimal? ActualKg, string Priority, string Status, string StatusText, string? Machine, string? OperatorName,
    DateTime? StartedAt, DateTime? EstimatedEnd, string RawMaterials, bool OrderAtRisk);

public sealed record SupplyRequestDto(int Id, DateTime CreatedAt, string Supplier, string Status, string StatusText, string Items,
    decimal TotalKg);

public sealed record PickupLineDto(int RawMaterialId, string RawMaterial, decimal OrderedKg, decimal? LoadedKg);

public sealed record RouteTaskDto(int Id, int Sequence, string Kind, string TypeName, DateTime? PlannedTime, string Status,
    string StatusText, string Description, decimal DistanceKm, decimal WeightKg, string? OrderNumber, string? Phone,
    IReadOnlyList<PickupLineDto> Lines, DateOnly? PostponedTo);

public sealed record RouteDto(int Id, DateOnly Date, int DriverId, string DriverName, string Status, string StatusText,
    decimal LoadKg, IReadOnlyList<RouteTaskDto> Tasks);

public sealed record NotificationDto(int Id, DateTime CreatedAt, string Severity, string Text, bool Read);

public sealed record AuditDto(DateTime Timestamp, int? UserId, string Action, string Entity, int? EntityId, string? OldValue, string? NewValue);

public sealed record EmployeeDto(int Id, string Login, string Name, string Role);
