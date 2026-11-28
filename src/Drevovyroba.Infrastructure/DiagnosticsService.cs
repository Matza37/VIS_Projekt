using Drevovyroba.Data.Json;
using Drevovyroba.Data.Sql;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Security;
using Drevovyroba.Infrastructure.External;

namespace Drevovyroba.Infrastructure;

/// <summary>Fasáda menu Diagnostika – ukázka vzorů a technického stavu (jen vlastník).</summary>
public sealed class DiagnosticsService(AppServices app)
{
    public IReadOnlyList<string> GetInfo(CurrentUser user)
    {
        AuthorizationService.Require(user, Role.Owner);
        return
        [
            $"Aktivní úložiště:      {app.DataStore.Name} (Abstract Factory: {app.DataStore.GetType().Name})",
            app.DataStore is JsonDataStoreFactory j ? $"Složka JSON:           {j.Directory}" : "Připojení:             PostgreSQL (DbConnectionFactory – Singleton)",
            $"Externí služby:        {app.External.Mode} (mapy: {(app.External.UseGateway ? "DistanceGateway → FakeMapApi → DistanceMapper" : "DistanceServiceStub")})",
            $"Čas:                   {app.Clock.Now:dd.MM.yyyy HH:mm}{(app.Clock.IsSimulated ? " (SIMULOVANÝ)" : "")}",
            $"Pozorovatelé událostí: {string.Join(", ", app.Publisher.Observers.Select(o => o.GetType().Name))}",
            $"Technický log:         {app.Logger.CurrentFile}"
        ];
    }

    public void SetClock(CurrentUser user, DateTime? simulated)
    {
        AuthorizationService.Require(user, Role.Owner);
        if (simulated is null) app.Clock.Reset(); else app.Clock.Set(simulated.Value);
    }

    public string ToggleExternalMode(CurrentUser user)
    {
        AuthorizationService.Require(user, Role.Owner);
        app.External.Toggle();
        return app.External.Mode;
    }

    public IReadOnlyList<string> GetCommandLog(CurrentUser user, int count)
    {
        AuthorizationService.Require(user, Role.Owner);
        return app.DataStore.GetCommandLog(count);
    }

    /// <summary>Ukázka Identity Map: v jedné Unit of Work stejná instance, v jiné nová.</summary>
    public IReadOnlyList<string> IdentityMapDemo(CurrentUser user)
    {
        AuthorizationService.Require(user, Role.Owner);
        using var uow1 = app.DataStore.CreateUnitOfWork();
        var a = uow1.Products.GetById(1);
        var b = uow1.Products.GetById(1);
        var lazyBefore = a?.IsRecipeLoaded ?? false;
        var recipe = a?.Recipe.Count ?? 0;
        uow1.Dispose();
        using var uow2 = app.DataStore.CreateUnitOfWork();
        var c = uow2.Products.GetById(1);
        return
        [
            $"Unit of Work #1: Products.GetById(1) dvakrát → ReferenceEquals = {ReferenceEquals(a, b)} (stejná instance z Identity Map)",
            $"Unit of Work #2: Products.GetById(1)        → ReferenceEquals s #1 = {ReferenceEquals(a, c)} (nová Unit of Work = nová Identity Map)",
            $"Lazy Load: receptura „{a?.Name}“ načtena před přístupem = {lazyBefore}, po přístupu k Recipe = {a?.IsRecipeLoaded} ({recipe} položek)"
        ];
    }

    public IReadOnlyList<string> GetTechLog(CurrentUser user, int count)
    {
        AuthorizationService.Require(user, Role.Owner);
        return app.Logger.Tail(count);
    }

    public IReadOnlyList<string> GetSentMessages(CurrentUser user)
    {
        AuthorizationService.Require(user, Role.Owner);
        return NotificationSenderStub.Sent.Reverse().Take(15).ToList();
    }

    public void ResetDemoData(CurrentUser user)
    {
        AuthorizationService.Require(user, Role.Owner);
        app.ResetDemoData();
    }

    public static IReadOnlyList<string> PatternMap() =>
    [
        "Vícevrstvá architektura  PL: Drevovyroba.Web, Drevovyroba.Console | BL: Drevovyroba.Domain | DAL: Data.Sql, Data.Json",
        "Domain Model             Domain/Model/*.cs (Order, Product, ProductionTask, DailyRoute …)",
        "Service Layer / Facade   Domain/Services/*Service.cs (ApplicationService = Layer Supertype)",
        "Data Mapper              Data.Sql/Mappers/Sql*Mapper.cs, Data.Json/Mappers/Json*Mapper",
        "Unit of Work             SqlUnitOfWork, JsonUnitOfWork (IUnitOfWork)",
        "Identity Map             Data.Sql/SqlUnitOfWork.cs, Data.Json/JsonUnitOfWork.cs (IdentityMap)",
        "Lazy Load                Order.Customer, Product.Recipe (Func předaná mapperem)",
        "Abstract Factory         IDataStoreFactory → SqlDataStoreFactory / JsonDataStoreFactory",
        "Singleton                AppConfig, DbConnectionFactory, DocumentNumberGenerator",
        "Strategy                 IDeliveryEstimateStrategy (3×), IShippingPriceStrategy, IDiscountPolicy",
        "Special Case             NoDiscount",
        "Observer                 DomainEventPublisher + AuditObserver, OwnerNotificationObserver, CustomerNotificationObserver",
        "Command                  Console/Commands (ICommand, CommandExecutor)",
        "Factory Method           RouteTaskCreator → DeliveryTaskCreator / PickupTaskCreator",
        "Template Method          RouteTaskMapperBase.Map/ToRows (Inheritance Mappers)",
        "Gateway + Mapper         DistanceGateway + DistanceMapper, SmsEmailGateway + MessageMapper",
        "Service Stub             DistanceServiceStub, NotificationSenderStub",
        "STI / CTI                route_tasks.task_type / user_accounts + customers, employees",
        "Embedded Value / LOB     Address, LogDimensions / order_items.delivery_configuration (jsonb)",
        "Value Object, DTO        Domain/Common/ValueObjects.cs, Domain/Dtos/Dtos.cs"
    ];
}
