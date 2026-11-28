using Drevovyroba.Data.Json;
using Drevovyroba.Data.Sql;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Events;
using Drevovyroba.Domain.Persistence;
using Drevovyroba.Domain.Services;
using Drevovyroba.Infrastructure.Configuration;
using Drevovyroba.Infrastructure.External;
using Drevovyroba.Infrastructure.Seeding;

namespace Drevovyroba.Infrastructure;

/// <summary>Výběr úložiště podle konfigurace (vrací konkrétní Abstract Factory).</summary>
public static class RepositoryFactory
{
    public static IDataStoreFactory Create(AppConfig config) => config.Storage == StorageKind.Json
        ? new JsonDataStoreFactory(config.JsonDirectory)
        : new SqlDataStoreFactory(config.ConnectionString);
}

/// <summary>
/// Kompozice aplikace (composition root) – sdílí ji web i konzole.
/// Vytvoří úložiště, externí služby, pozorovatele a všechny fasády BL.
/// </summary>
public sealed class AppServices
{
    public AppConfig Config { get; }
    public IDataStoreFactory DataStore { get; }
    public SimulatedClock Clock { get; } = new();
    public AppLogger Logger { get; }
    public ExternalServices External { get; }
    public DomainEventPublisher Publisher { get; } = new();

    public AuthService Auth { get; }
    public CatalogService Catalog { get; }
    public OrderService Orders { get; }
    public CustomerService Customers { get; }
    public InventoryService Inventory { get; }
    public ProductionService Production { get; }
    public SupplyService Supply { get; }
    public LogisticsService Logistics { get; }
    public NotificationService Notifications { get; }
    public DiagnosticsService Diagnostics { get; }

    public AppServices(AppConfig config)
    {
        Config = config;
        // Jednotné české formátování čísel a dat v UI (konzole i web)
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("cs-CZ");
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("cs-CZ");
        Logger = new AppLogger(config.LogDirectory);
        DomainTime.Use(() => Clock.Now);
        External = new ExternalServices(Logger, config.ExternalServices.Equals("gateway", StringComparison.OrdinalIgnoreCase));
        DataStore = RepositoryFactory.Create(config);

        // Observer: registrace pozorovatelů doménových událostí
        Publisher.Subscribe(new AuditObserver(Clock));
        Publisher.Subscribe(new OwnerNotificationObserver());
        Publisher.Subscribe(new CustomerNotificationObserver(External, Clock));

        var ctx = new ServiceContext { DataStore = DataStore, Clock = Clock, Distance = External, Publisher = Publisher, Logger = Logger };
        Auth = new AuthService(ctx);
        Catalog = new CatalogService(ctx);
        Orders = new OrderService(ctx);
        Customers = new CustomerService(ctx);
        Inventory = new InventoryService(ctx);
        Production = new ProductionService(ctx);
        Supply = new SupplyService(ctx);
        Logistics = new LogisticsService(ctx);
        Notifications = new NotificationService(ctx);
        Diagnostics = new DiagnosticsService(this);
    }

    /// <summary>Při prvním spuštění (nebo s --reset) vytvoří schéma a demo data.</summary>
    public void EnsureData()
    {
        if (!Config.ResetData && DataStore.HasData()) return;
        ResetDemoData();
    }

    public void ResetDemoData()
    {
        DataStore.InitializeSchema(drop: true);
        DemoDataSeeder.Seed(DataStore, Clock, External);
        Logger.Info("Seed", $"Demo data vytvořena ({DataStore.Name}).");
    }
}
