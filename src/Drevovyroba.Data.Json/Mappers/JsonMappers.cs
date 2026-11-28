using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Data.Json.Mappers;

// ---------- Uživatelé (Class Table Inheritance: user_accounts + customers / employees) ----------

internal static class AccountMapping
{
    public static void Fill(UserAccount a, UserAccountRecord r)
    {
        a.Login = r.Login; a.PasswordHash = r.PasswordHash; a.PasswordSalt = r.PasswordSalt;
        a.Role = Enum.Parse<Role>(r.Role); a.CreatedAt = r.CreatedAt; a.UpdatedAt = r.UpdatedAt;
    }

    public static JsonEntry Entry(UserAccount a) => new("user_accounts", new UserAccountRecord
    {
        Id = a.Id, Login = a.Login, PasswordHash = a.PasswordHash, PasswordSalt = a.PasswordSalt, Role = a.Role.ToString(),
        CreatedAt = a.CreatedAt, UpdatedAt = a.UpdatedAt
    }, id => a.Id = id);
}

internal sealed class JsonCustomerMapper(JsonUnitOfWork uow) : JsonMapperBase<Customer, CustomerRecord>(uow), ICustomerRepository
{
    protected override string Table => "customers";

    protected override Customer Map(CustomerRecord r)
    {
        var c = new Customer { FirstName = r.FirstName, LastName = r.LastName, Email = r.Email, Phone = r.Phone, Address = Addr(r.Street, r.City, r.Zip) };
        AccountMapping.Fill(c, RecordsOf<UserAccountRecord>("user_accounts").First(a => a.Id == r.Id));
        return c;
    }

    public override IEnumerable<JsonEntry> ToRecords(Customer c)
    {
        yield return AccountMapping.Entry(c);
        yield return new JsonEntry("customers", new CustomerRecord
        {
            Id = c.Id, FirstName = c.FirstName, LastName = c.LastName, Email = c.Email, Phone = c.Phone,
            Street = c.Address?.Street, City = c.Address?.City, Zip = c.Address?.Zip
        }) { IdFromParent = true };
    }

    public Customer? GetByEmail(string email) => Find(r => r.Email == email.ToLowerInvariant()).FirstOrDefault();

    public Customer? GetByLogin(string login)
    {
        var acc = RecordsOf<UserAccountRecord>("user_accounts").FirstOrDefault(a => a.Login == login && a.Role == nameof(Role.Customer));
        return acc is null ? null : GetById(acc.Id);
    }
}

internal sealed class JsonEmployeeMapper(JsonUnitOfWork uow) : JsonMapperBase<Employee, EmployeeRecord>(uow), IEmployeeRepository
{
    protected override string Table => "employees";

    protected override Employee Map(EmployeeRecord r)
    {
        var e = new Employee { FirstName = r.FirstName, LastName = r.LastName, Phone = r.Phone, Active = r.Active };
        AccountMapping.Fill(e, RecordsOf<UserAccountRecord>("user_accounts").First(a => a.Id == r.Id));
        return e;
    }

    public override IEnumerable<JsonEntry> ToRecords(Employee e)
    {
        yield return AccountMapping.Entry(e);
        yield return new JsonEntry("employees", new EmployeeRecord { Id = e.Id, FirstName = e.FirstName, LastName = e.LastName, Phone = e.Phone, Active = e.Active })
            { IdFromParent = true };
    }

    public Employee? GetByLogin(string login)
    {
        var acc = RecordsOf<UserAccountRecord>("user_accounts").FirstOrDefault(a => a.Login == login && a.Role != nameof(Role.Customer));
        return acc is null ? null : GetById(acc.Id);
    }

    public IReadOnlyList<Employee> GetByRole(Role role)
    {
        var ids = RecordsOf<UserAccountRecord>("user_accounts").Where(a => a.Role == role.ToString()).Select(a => a.Id).ToHashSet();
        return Find(r => ids.Contains(r.Id));
    }
}

// ---------- Katalog a sklad ----------

internal sealed class JsonSupplierMapper(JsonUnitOfWork uow) : JsonMapperBase<Supplier, SupplierRecord>(uow), ISupplierRepository
{
    protected override string Table => "suppliers";

    protected override Supplier Map(SupplierRecord r) => new()
    {
        Name = r.Name, Address = Addr(r.Street, r.City, r.Zip), Phone = r.Phone, DistanceKm = r.DistanceKm,
        LeadTimeDays = r.LeadTimeDays, CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt
    };

    public override IEnumerable<JsonEntry> ToRecords(Supplier s)
    {
        yield return Entry("suppliers", new SupplierRecord
        {
            Id = s.Id, Name = s.Name, Street = s.Address?.Street, City = s.Address?.City, Zip = s.Address?.Zip, Phone = s.Phone,
            DistanceKm = s.DistanceKm, LeadTimeDays = s.LeadTimeDays, CreatedAt = s.CreatedAt, UpdatedAt = s.UpdatedAt
        }, s);
    }
}

internal sealed class JsonRawMaterialMapper(JsonUnitOfWork uow) : JsonMapperBase<RawMaterial, RawMaterialRecord>(uow), IRawMaterialRepository
{
    protected override string Table => "raw_materials";

    protected override RawMaterial Map(RawMaterialRecord r) => new()
    {
        Name = r.Name, StockKg = r.StockKg, ReservedKg = r.ReservedKg, MinStockKg = r.MinStockKg,
        DefaultSupplier = r.DefaultSupplierId is { } sid ? Uow.Suppliers.GetById(sid) : null,
        CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt
    };

    public override IEnumerable<JsonEntry> ToRecords(RawMaterial m)
    {
        yield return Entry("raw_materials", new RawMaterialRecord
        {
            Id = m.Id, Name = m.Name, StockKg = m.StockKg, ReservedKg = m.ReservedKg, MinStockKg = m.MinStockKg,
            DefaultSupplierId = Id(m.DefaultSupplier), CreatedAt = m.CreatedAt, UpdatedAt = m.UpdatedAt
        }, m);
    }
}

/// <summary>Mapper výrobků – receptura (product_materials) se načítá líně.</summary>
internal sealed class JsonProductMapper(JsonUnitOfWork uow) : JsonMapperBase<Product, ProductRecord>(uow), IProductRepository
{
    protected override string Table => "products";

    protected override Product Map(ProductRecord r)
    {
        var p = new Product
        {
            Name = r.Name, Type = Parse<ProductType>(r.Type), Description = r.Description, SaleUnit = r.SaleUnit, UnitWeightKg = r.UnitWeightKg,
            Price = new Money(r.Price), StockKg = r.StockKg, ReservedKg = r.ReservedKg, MinStockKg = r.MinStockKg, Active = r.Active,
            CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt
        };
        var id = r.Id;
        p.SetRecipeLoader(() => RecordsOf<ProductMaterialRecord>("product_materials").Where(x => x.ProductId == id).OrderBy(x => x.RawMaterialId).ToList()
            .Select(x => new RecipeItem(Uow.RawMaterials.GetById(x.RawMaterialId)!, x.SharePercent)));
        return p;
    }

    public override IEnumerable<JsonEntry> ToRecords(Product p)
    {
        yield return Entry("products", new ProductRecord
        {
            Id = p.Id, Name = p.Name, Type = p.Type.ToString(), Description = p.Description, SaleUnit = p.SaleUnit, UnitWeightKg = p.UnitWeightKg,
            Price = p.Price.Amount, StockKg = p.StockKg, ReservedKg = p.ReservedKg, MinStockKg = p.MinStockKg, Active = p.Active,
            CreatedAt = p.CreatedAt, UpdatedAt = p.UpdatedAt
        }, p);
        if (p.IsRecipeLoaded) // InsertOnly: vloží se jen s novým výrobkem
            foreach (var i in p.Recipe)
                yield return new JsonEntry("product_materials",
                    new ProductMaterialRecord { ProductId = p.Id, RawMaterialId = i.RawMaterial.Id, SharePercent = i.SharePercent }) { InsertOnly = true };
    }

    public IReadOnlyList<Product> GetActive() => Find(r => r.Active);
    /// <summary>V JSON režimu zámek řádků zajišťuje souborový zámek celé Unit of Work.</summary>
    public IReadOnlyList<Product> GetForUpdate(IEnumerable<int> ids) { var set = ids.ToHashSet(); return Find(r => set.Contains(r.Id)); }
}

// ---------- Objednávky (Dependent Mapping položek, Serialized LOB konfigurace) ----------

internal sealed class JsonOrderMapper(JsonUnitOfWork uow) : JsonMapperBase<Order, OrderRecord>(uow), IOrderRepository
{
    protected override string Table => "orders";

    protected override Order Map(OrderRecord r)
    {
        var o = new Order
        {
            Number = r.Number, Status = Parse<OrderStatus>(r.Status), DistanceKm = r.DistanceKm, EstimatedDelivery = r.EstimatedDelivery,
            DeliveryAddress = new Address(r.DeliveryStreet, r.DeliveryCity, r.DeliveryZip), ContactPhone = r.ContactPhone, Note = r.Note,
            GoodsPrice = new Money(r.GoodsPrice), ShippingPrice = new Money(r.ShippingPrice), Discount = new Money(r.Discount),
            TotalPrice = new Money(r.TotalPrice), AtRisk = r.AtRisk, CreatedByEmployeeId = r.CreatedByEmployeeId,
            CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt
        };
        var cid = r.CustomerId;
        o.SetCustomerLoader(cid, () => Uow.Customers.GetById(cid)!);
        foreach (var i in RecordsOf<OrderItemRecord>("order_items").Where(i => i.OrderId == r.Id).OrderBy(i => i.Id).ToList())
            o.ItemList.Add(new OrderItem
            {
                Id = i.Id, Product = Uow.Products.GetById(i.ProductId)!, Quantity = i.Quantity, UnitPrice = new Money(i.UnitPrice),
                Dimensions = i.LogLengthCm is { } len ? new LogDimensions(len, i.LogMaxSplitWidthCm ?? 15) : null,
                Configuration = i.DeliveryConfiguration is { } c
                    ? new DeliveryConfiguration(Parse<PackagingType>(c.Packaging), c.MaxMoisturePercent, c.UnloadingNote) : null
            });
        return o;
    }

    public override IEnumerable<JsonEntry> ToRecords(Order o)
    {
        yield return Entry("orders", new OrderRecord
        {
            Id = o.Id, Number = o.Number, CustomerId = o.CustomerId, Status = o.Status.ToString(), DistanceKm = o.DistanceKm,
            EstimatedDelivery = o.EstimatedDelivery, DeliveryStreet = o.DeliveryAddress.Street, DeliveryCity = o.DeliveryAddress.City,
            DeliveryZip = o.DeliveryAddress.Zip, ContactPhone = o.ContactPhone, Note = o.Note, GoodsPrice = o.GoodsPrice.Amount,
            ShippingPrice = o.ShippingPrice.Amount, Discount = o.Discount.Amount, TotalPrice = o.TotalPrice.Amount, AtRisk = o.AtRisk,
            CreatedByEmployeeId = o.CreatedByEmployeeId, CreatedAt = o.CreatedAt, UpdatedAt = o.UpdatedAt
        }, o);
        foreach (var i in o.ItemList)
            yield return new JsonEntry("order_items", new OrderItemRecord
            {
                Id = i.Id, OrderId = o.Id, ProductId = i.Product.Id, Quantity = i.Quantity, UnitPrice = i.UnitPrice.Amount,
                LogLengthCm = i.Dimensions?.LengthCm, LogMaxSplitWidthCm = i.Dimensions?.MaxSplitWidthCm,
                DeliveryConfiguration = i.Configuration is null ? null : new DeliveryConfigurationRecord
                {
                    Packaging = i.Configuration.Packaging.ToString(), MaxMoisturePercent = i.Configuration.MaxMoisturePercent,
                    UnloadingNote = i.Configuration.UnloadingNote
                }
            }, id => i.Id = id);
    }

    public Order? GetByNumber(string number) => Find(r => r.Number == number).FirstOrDefault();
    public IReadOnlyList<Order> GetByCustomer(int customerId) => Find(r => r.CustomerId == customerId);
    public IReadOnlyList<Order> GetByStatus(params OrderStatus[] statuses)
    {
        var s = statuses.Select(x => x.ToString()).ToHashSet();
        return Find(r => s.Contains(r.Status));
    }
}

// ---------- Výroba ----------

internal sealed class JsonMachineMapper(JsonUnitOfWork uow) : JsonMapperBase<Machine, MachineRecord>(uow), IMachineRepository
{
    protected override string Table => "machines";

    protected override Machine Map(MachineRecord r) => new()
    {
        Name = r.Name, ProductionType = Parse<ProductType>(r.ProductionType), CapacityKgPerHour = r.CapacityKgPerHour,
        Status = Parse<MachineStatus>(r.Status), CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt
    };

    public override IEnumerable<JsonEntry> ToRecords(Machine m)
    {
        yield return Entry("machines", new MachineRecord
        {
            Id = m.Id, Name = m.Name, ProductionType = m.ProductionType.ToString(), CapacityKgPerHour = m.CapacityKgPerHour,
            Status = m.Status.ToString(), CreatedAt = m.CreatedAt, UpdatedAt = m.UpdatedAt
        }, m);
    }
}

internal sealed class JsonProductionTaskMapper(JsonUnitOfWork uow) : JsonMapperBase<ProductionTask, ProductionTaskRecord>(uow), IProductionTaskRepository
{
    protected override string Table => "production_tasks";

    protected override ProductionTask Map(ProductionTaskRecord r) => new()
    {
        Number = r.Number, Product = Uow.Products.GetById(r.ProductId)!, Order = r.OrderId is { } oid ? Uow.Orders.GetById(oid) : null,
        PlannedKg = r.PlannedKg, ActualKg = r.ActualKg, Priority = Parse<Priority>(r.Priority), Status = Parse<ProductionStatus>(r.Status),
        Machine = r.MachineId is { } mid ? Uow.Machines.GetById(mid) : null,
        Operator = r.OperatorId is { } eid ? Uow.Employees.GetById(eid) : null,
        StartedAt = r.StartedAt, EstimatedEnd = r.EstimatedEnd, FinishedAt = r.FinishedAt, CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt
    };

    public override IEnumerable<JsonEntry> ToRecords(ProductionTask t)
    {
        yield return Entry("production_tasks", new ProductionTaskRecord
        {
            Id = t.Id, Number = t.Number, ProductId = t.Product.Id, OrderId = Id(t.Order), PlannedKg = t.PlannedKg, ActualKg = t.ActualKg,
            Priority = t.Priority.ToString(), Status = t.Status.ToString(), MachineId = Id(t.Machine), OperatorId = Id(t.Operator),
            StartedAt = t.StartedAt, EstimatedEnd = t.EstimatedEnd, FinishedAt = t.FinishedAt, CreatedAt = t.CreatedAt, UpdatedAt = t.UpdatedAt
        }, t);
    }

    private static readonly HashSet<string> Open = [nameof(ProductionStatus.VeFronte), nameof(ProductionStatus.Probiha), nameof(ProductionStatus.Pozastaveno)];
    public IReadOnlyList<ProductionTask> GetOpen() => Find(r => Open.Contains(r.Status));
    public IReadOnlyList<ProductionTask> GetByOrder(int orderId) => Find(r => r.OrderId == orderId);
    public ProductionTask? GetActiveOnMachine(int machineId) =>
        Find(r => r.MachineId == machineId && r.Status is nameof(ProductionStatus.Probiha) or nameof(ProductionStatus.Pozastaveno)).FirstOrDefault();
}

internal sealed class JsonFaultLogMapper(JsonUnitOfWork uow) : JsonMapperBase<FaultLog, FaultLogRecord>(uow), IFaultLogRepository
{
    protected override string Table => "fault_logs";

    protected override FaultLog Map(FaultLogRecord r) => new()
    {
        Machine = Uow.Machines.GetById(r.MachineId)!, ProductionTask = r.ProductionTaskId is { } t ? Uow.ProductionTasks.GetById(t) : null,
        FaultType = Parse<FaultType>(r.FaultType), DelayMinutes = r.DelayMinutes, Description = r.Description,
        ReportedBy = r.ReportedBy is { } e ? Uow.Employees.GetById(e) : null, CreatedAt = r.CreatedAt, UpdatedAt = r.CreatedAt
    };

    public override IEnumerable<JsonEntry> ToRecords(FaultLog f)
    {
        yield return Entry("fault_logs", new FaultLogRecord
        {
            Id = f.Id, MachineId = f.Machine.Id, ProductionTaskId = Id(f.ProductionTask), FaultType = f.FaultType.ToString(),
            DelayMinutes = f.DelayMinutes, Description = f.Description, ReportedBy = Id(f.ReportedBy), CreatedAt = f.CreatedAt
        }, f);
    }

    public IReadOnlyList<FaultLog> GetByMachine(int machineId) => Find(r => r.MachineId == machineId);
}

// ---------- Suroviny od dodavatelů ----------

internal sealed class JsonSupplyRequestMapper(JsonUnitOfWork uow) : JsonMapperBase<SupplyRequest, SupplyRequestRecord>(uow), ISupplyRequestRepository
{
    protected override string Table => "supply_requests";

    protected override SupplyRequest Map(SupplyRequestRecord r)
    {
        var s = new SupplyRequest { Supplier = Uow.Suppliers.GetById(r.SupplierId)!, Status = Parse<SupplyRequestStatus>(r.Status), CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt };
        foreach (var i in RecordsOf<SupplyRequestItemRecord>("supply_request_items").Where(i => i.SupplyRequestId == r.Id).OrderBy(i => i.Id).ToList())
            s.ItemList.Add(new SupplyRequestItem { Id = i.Id, RawMaterial = Uow.RawMaterials.GetById(i.RawMaterialId)!, QuantityKg = i.QuantityKg });
        return s;
    }

    public override IEnumerable<JsonEntry> ToRecords(SupplyRequest s)
    {
        yield return Entry("supply_requests", new SupplyRequestRecord
            { Id = s.Id, SupplierId = s.Supplier.Id, Status = s.Status.ToString(), CreatedAt = s.CreatedAt, UpdatedAt = s.UpdatedAt }, s);
        foreach (var i in s.ItemList)
            yield return new JsonEntry("supply_request_items", new SupplyRequestItemRecord
                { Id = i.Id, SupplyRequestId = s.Id, RawMaterialId = i.RawMaterial.Id, QuantityKg = i.QuantityKg }, id => i.Id = id);
    }

    public IReadOnlyList<SupplyRequest> GetByStatus(params SupplyRequestStatus[] statuses)
    {
        var set = statuses.Select(s => s.ToString()).ToHashSet();
        return Find(r => set.Contains(r.Status));
    }
}

// ---------- Notifikace, komunikace, audit, čítače ----------

internal sealed class JsonNotificationMapper(JsonUnitOfWork uow) : JsonMapperBase<Notification, NotificationRecord>(uow), INotificationRepository
{
    protected override string Table => "notifications";

    protected override Notification Map(NotificationRecord r) => new()
    {
        RecipientId = r.RecipientId, Severity = Parse<Severity>(r.Severity), Text = r.Text, Read = r.IsRead, CreatedAt = r.CreatedAt, UpdatedAt = r.CreatedAt
    };

    public override IEnumerable<JsonEntry> ToRecords(Notification n)
    {
        yield return Entry("notifications", new NotificationRecord
            { Id = n.Id, RecipientId = n.RecipientId, Severity = n.Severity.ToString(), Text = n.Text, IsRead = n.Read, CreatedAt = n.CreatedAt }, n);
    }

    public IReadOnlyList<Notification> GetForRecipient(int employeeId, bool unreadOnly) =>
        Find(r => (r.RecipientId is null || r.RecipientId == employeeId) && (!unreadOnly || !r.IsRead));
}

internal sealed class JsonCommunicationLogMapper(JsonUnitOfWork uow) : JsonMapperBase<CommunicationLog, CommunicationLogRecord>(uow), ICommunicationLogRepository
{
    protected override string Table => "communication_logs";

    protected override CommunicationLog Map(CommunicationLogRecord r) => new(r.CustomerId, r.OrderId)
    {
        Channel = Parse<Channel>(r.Channel), Text = r.Text, SentAt = r.SentAt, CreatedAt = r.SentAt, UpdatedAt = r.SentAt
    };

    public override IEnumerable<JsonEntry> ToRecords(CommunicationLog c)
    {
        yield return Entry("communication_logs", new CommunicationLogRecord
            { Id = c.Id, CustomerId = c.CustomerId, OrderId = c.OrderId, Channel = c.Channel.ToString(), Text = c.Text, SentAt = c.SentAt }, c);
    }

    public IReadOnlyList<CommunicationLog> GetByOrder(int orderId) => Find(r => r.OrderId == orderId);
}

internal sealed class JsonAuditLogMapper(JsonUnitOfWork uow) : JsonMapperBase<AuditLog, AuditLogRecord>(uow), IAuditLogRepository
{
    protected override string Table => "audit_logs";

    protected override AuditLog Map(AuditLogRecord r) => new(r.EntityId)
    {
        UserId = r.UserId, Action = r.Action, Entity = r.Entity, OldValue = r.OldValue, NewValue = r.NewValue, Timestamp = r.Timestamp,
        CreatedAt = r.Timestamp, UpdatedAt = r.Timestamp
    };

    public override IEnumerable<JsonEntry> ToRecords(AuditLog a)
    {
        yield return Entry("audit_logs", new AuditLogRecord
        {
            Id = a.Id, UserId = a.UserId, Action = a.Action, Entity = a.Entity, EntityId = a.EntityId,
            OldValue = a.OldValue, NewValue = a.NewValue, Timestamp = a.Timestamp
        }, a);
    }

    public IReadOnlyList<AuditLog> GetRecent(int count, string? entity = null) =>
        Records.Where(r => entity is null || r.Entity == entity).OrderByDescending(r => r.Id).Take(count).ToList().Select(Load).ToList();
}

internal sealed class JsonSequenceGateway(JsonFileStore store) : ISequenceRepository
{
    public int Next(string name, int year) => store.NextDocument(name, year);
}
