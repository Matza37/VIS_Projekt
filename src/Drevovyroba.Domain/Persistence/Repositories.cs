using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Events;
using Drevovyroba.Domain.Model;

namespace Drevovyroba.Domain.Persistence;

// Rozhraní repozitářů jsou v BL, implementace (Data Mapper) v DAL – Dependency Inversion.

public interface IRepository<T> where T : BaseEntity
{
    T? GetById(int id);
    IReadOnlyList<T> GetAll();
    /// <summary>Zaregistruje novou entitu do Unit of Work (uloží se při Commit).</summary>
    void Add(T entity);
}

public interface ICustomerRepository : IRepository<Customer>
{
    Customer? GetByEmail(string email);
    Customer? GetByLogin(string login);
}

public interface IEmployeeRepository : IRepository<Employee>
{
    Employee? GetByLogin(string login);
    IReadOnlyList<Employee> GetByRole(Role role);
}

public interface IProductRepository : IRepository<Product>
{
    IReadOnlyList<Product> GetActive();
    /// <summary>Načte produkty se zámkem řádků (SQL: SELECT … FOR UPDATE) – ochrana rezervací při souběhu.</summary>
    IReadOnlyList<Product> GetForUpdate(IEnumerable<int> ids);
}

public interface IRawMaterialRepository : IRepository<RawMaterial>;

public interface ISupplierRepository : IRepository<Supplier>;

public interface IOrderRepository : IRepository<Order>
{
    Order? GetByNumber(string number);
    IReadOnlyList<Order> GetByCustomer(int customerId);
    IReadOnlyList<Order> GetByStatus(params OrderStatus[] statuses);
}

public interface IProductionTaskRepository : IRepository<ProductionTask>
{
    IReadOnlyList<ProductionTask> GetOpen();
    IReadOnlyList<ProductionTask> GetByOrder(int orderId);
    ProductionTask? GetActiveOnMachine(int machineId);
}

public interface IMachineRepository : IRepository<Machine>;

public interface IFaultLogRepository : IRepository<FaultLog>
{
    IReadOnlyList<FaultLog> GetByMachine(int machineId);
}

public interface ISupplyRequestRepository : IRepository<SupplyRequest>
{
    IReadOnlyList<SupplyRequest> GetByStatus(params SupplyRequestStatus[] statuses);
}

public interface IRouteRepository : IRepository<DailyRoute>
{
    IReadOnlyList<DailyRoute> GetByDate(DateOnly date);
    DailyRoute? GetByDriverAndDate(int driverId, DateOnly date);
    /// <summary>Plán jízd, který obsahuje daný úkol jízdy.</summary>
    DailyRoute? GetByTaskId(int routeTaskId);
    /// <summary>Id objednávek a požadavků, které už mají nedokončený úkol jízdy.</summary>
    (IReadOnlySet<int> OrderIds, IReadOnlySet<int> SupplyRequestIds) GetScheduledReferences();
}

public interface INotificationRepository : IRepository<Notification>
{
    IReadOnlyList<Notification> GetForRecipient(int employeeId, bool unreadOnly);
}

public interface ICommunicationLogRepository : IRepository<CommunicationLog>
{
    IReadOnlyList<CommunicationLog> GetByOrder(int orderId);
}

public interface IAuditLogRepository : IRepository<AuditLog>
{
    IReadOnlyList<AuditLog> GetRecent(int count, string? entity = null);
}

/// <summary>Číselné řady dokladů (tabulka sequences / _sequences.json).</summary>
public interface ISequenceRepository
{
    int Next(string name, int year);
}

/// <summary>Výsledek uložení – seznam změn pro výpis „Změny v úložišti“.</summary>
public sealed record CommitResult(IReadOnlyList<string> Changes)
{
    public static readonly CommitResult Empty = new([]);
}

/// <summary>
/// Unit of Work – sleduje načtené (Identity Map), nové a odebrané objekty a vše uloží v jedné transakci.
/// Změněné objekty pozná porovnáním se stavem při načtení.
/// </summary>
public interface IUnitOfWork : IDisposable
{
    string StorageName { get; }

    ICustomerRepository Customers { get; }
    IEmployeeRepository Employees { get; }
    IProductRepository Products { get; }
    IRawMaterialRepository RawMaterials { get; }
    ISupplierRepository Suppliers { get; }
    IOrderRepository Orders { get; }
    IProductionTaskRepository ProductionTasks { get; }
    IMachineRepository Machines { get; }
    IFaultLogRepository FaultLogs { get; }
    ISupplyRequestRepository SupplyRequests { get; }
    IRouteRepository Routes { get; }
    INotificationRepository Notifications { get; }
    ICommunicationLogRepository CommunicationLogs { get; }
    IAuditLogRepository AuditLogs { get; }
    ISequenceRepository Sequences { get; }

    void RegisterNew(BaseEntity entity);
    void RegisterRemoved(BaseEntity entity);

    /// <summary>Doménové události – zpracují je pozorovatelé před uložením.</summary>
    void AddEvent(DomainEvent domainEvent);
    IReadOnlyList<DomainEvent> DequeueEvents();

    /// <summary>Akce, které se provedou až po úspěšném Commit (např. odeslání SMS).</summary>
    void AfterCommit(Action action);
    IReadOnlyList<Action> DequeueAfterCommitActions();

    CommitResult Commit();
    void Rollback();
}

/// <summary>Abstract Factory – vytváří Unit of Work pro zvolené úložiště (SQL / JSON).</summary>
public interface IDataStoreFactory
{
    string Name { get; }
    IUnitOfWork CreateUnitOfWork();
    /// <summary>Vytvoří schéma (smaže stávající data, pokud drop = true).</summary>
    void InitializeSchema(bool drop);
    bool HasData();
    /// <summary>Text pro diagnostiku (např. posledních N SQL příkazů).</summary>
    IReadOnlyList<string> GetCommandLog(int count);
}
