using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Domain.Events;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;
using Drevovyroba.Domain.Security;

namespace Drevovyroba.Domain.Services;

/// <summary>Fasáda UC-26 Registrace a UC-27 Přihlášení.</summary>
public sealed class AuthService(ServiceContext context) : ApplicationService(context)
{
    public const string InvalidLogin = "Neplatné uživatelské jméno nebo heslo.";

    public CurrentUser Login(string login, string password) => Run(nameof(Login), uow =>
    {
        login = (login ?? "").Trim();
        UserAccount? account = uow.Employees.GetByLogin(login);
        if (account is Employee { Active: false }) account = null;
        account ??= uow.Customers.GetByLogin(login.ToLowerInvariant());

        if (account is null || !PasswordHasher.IsPasswordValid(password ?? "", account.PasswordHash, account.PasswordSalt))
        {
            uow.AddEvent(new LoginFailedEvent(login.Length > 100 ? login[..100] : login));
            Complete(uow);
            throw new DomainException(InvalidLogin);
        }
        return ToCurrentUser(account);
    });

    public CurrentUser RegisterCustomer(RegisterCustomerDto dto) => Run(nameof(RegisterCustomer), uow =>
    {
        PasswordHasher.EnsureStrong(dto.Password);
        var address = CustomerService.OptionalAddress(dto.Street, dto.City, dto.Zip);
        var email = (dto.Email ?? "").Trim().ToLowerInvariant();
        var customer = uow.Customers.GetByEmail(email);
        if (customer is null)
        {
            customer = new Customer(dto.FirstName, dto.LastName, email, dto.Phone, address);
            uow.Customers.Add(customer);
        }
        else
        {
            // Neregistrovaný zákazník (např. z telefonické objednávky) – doplní se mu účet.
            if (customer.IsRegistered) throw new DomainException("Účet s tímto e-mailem již existuje.");
            customer.UpdateProfile(dto.FirstName, dto.LastName, dto.Phone ?? customer.Phone, address ?? customer.Address);
        }
        var salt = PasswordHasher.GenerateSalt();
        customer.Register(PasswordHasher.GetHash(dto.Password, salt), salt);
        Complete(uow);
        return ToCurrentUser(customer);
    });

    public CurrentUser? GetCurrentUser(int id) => Run(nameof(GetCurrentUser), uow =>
    {
        UserAccount? a = (UserAccount?)uow.Employees.GetById(id) ?? uow.Customers.GetById(id);
        return a is null ? null : ToCurrentUser(a);
    });

    public IReadOnlyList<EmployeeDto> GetEmployees(CurrentUser user) => Run(nameof(GetEmployees), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        return uow.Employees.GetAll().Select(e => new EmployeeDto(e.Id, e.Login ?? "", e.DisplayName, e.Role.Text())).ToList();
    });

    private static CurrentUser ToCurrentUser(UserAccount a) => new(a.Id, a.Login ?? "", a.Role, a.DisplayName);
}

/// <summary>Fasáda UC-03 Správa profilu a zákazníci pro telefonické objednávky (UC-06).</summary>
public sealed class CustomerService(ServiceContext context) : ApplicationService(context)
{
    public ProfileDto GetProfile(CurrentUser user) => Run(nameof(GetProfile), uow =>
    {
        AuthorizationService.Require(user, Role.Customer);
        return Load(uow, user).ToProfile();
    });

    public OperationResult UpdateProfile(CurrentUser user, ProfileDto dto) => Run(nameof(UpdateProfile), uow =>
    {
        AuthorizationService.Require(user, Role.Customer);
        var c = Load(uow, user);
        c.UpdateProfile(dto.FirstName, dto.LastName, dto.Phone, OptionalAddress(dto.Street, dto.City, dto.Zip));
        return Result("Profil byl uložen.", Complete(uow));
    });

    public IReadOnlyList<CustomerDto> ListCustomers(CurrentUser user) => Run(nameof(ListCustomers), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        return uow.Customers.GetAll().OrderBy(c => c.LastName).Select(c => c.ToDto()).ToList();
    });

    /// <summary>UC-06: najde zákazníka podle e-mailu, nebo založí neregistrovaného (bez účtu).</summary>
    public CustomerDto FindOrCreateUnregistered(CurrentUser user, string firstName, string lastName, string email, string? phone,
        string? street, string? city, string? zip) => Run(nameof(FindOrCreateUnregistered), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        var existing = uow.Customers.GetByEmail(email.Trim().ToLowerInvariant());
        if (existing is not null) return existing.ToDto();
        var c = new Customer(firstName, lastName, email, phone, OptionalAddress(street, city, zip));
        uow.Customers.Add(c);
        Complete(uow);
        return c.ToDto();
    });

    internal static Address? OptionalAddress(string? street, string? city, string? zip) =>
        string.IsNullOrWhiteSpace(street) && string.IsNullOrWhiteSpace(city) && string.IsNullOrWhiteSpace(zip)
            ? null : new Address(street ?? "", city ?? "", zip ?? "");

    private static Customer Load(IUnitOfWork uow, CurrentUser user) =>
        uow.Customers.GetById(user.Id ?? 0) ?? throw new NotFoundException("Zákazník nenalezen.");
}

/// <summary>Fasáda UC-28 Katalog.</summary>
public sealed class CatalogService(ServiceContext context) : ApplicationService(context)
{
    public IReadOnlyList<ProductDto> GetProducts(ProductFilter filter) => Run(nameof(GetProducts), uow =>
    {
        IEnumerable<Product> q = uow.Products.GetActive();
        if (!string.IsNullOrWhiteSpace(filter.Search))
            q = q.Where(p => p.Name.Contains(filter.Search.Trim(), StringComparison.CurrentCultureIgnoreCase)
                          || (p.Description ?? "").Contains(filter.Search.Trim(), StringComparison.CurrentCultureIgnoreCase));
        if (Enum.TryParse<ProductType>(filter.Type, true, out var type)) q = q.Where(p => p.Type == type);
        if (!string.IsNullOrWhiteSpace(filter.Material))
            q = q.Where(p => p.MaterialNames.Any(m => m.Equals(filter.Material, StringComparison.CurrentCultureIgnoreCase)));
        if (filter.PriceFrom is { } from) q = q.Where(p => p.Price.Amount >= from);
        if (filter.PriceTo is { } to) q = q.Where(p => p.Price.Amount <= to);
        return q.OrderBy(p => p.Type).ThenBy(p => p.Name).Select(p => p.ToDto()).ToList();
    });

    public ProductDto GetProduct(int id) => Run(nameof(GetProduct), uow =>
        (uow.Products.GetById(id) ?? throw new NotFoundException("Výrobek nenalezen.")).ToDto());
}

/// <summary>Fasáda UC-24 Notifikace a auditní záznamy.</summary>
public sealed class NotificationService(ServiceContext context) : ApplicationService(context)
{
    public IReadOnlyList<NotificationDto> GetNotifications(CurrentUser user, bool unreadOnly) => Run(nameof(GetNotifications), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        return uow.Notifications.GetForRecipient(user.Id ?? 0, unreadOnly).OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Select(n => n.ToDto()).ToList();
    });

    public int CountUnread(CurrentUser user) => Run(nameof(CountUnread), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        return uow.Notifications.GetForRecipient(user.Id ?? 0, true).Count;
    });

    public OperationResult MarkRead(CurrentUser user, int? id) => Run(nameof(MarkRead), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        var list = uow.Notifications.GetForRecipient(user.Id ?? 0, true).Where(n => id is null || n.Id == id).ToList();
        foreach (var n in list) n.MarkRead();
        return Result($"Označeno jako přečtené: {list.Count}.", Complete(uow));
    });

    public IReadOnlyList<AuditDto> GetAudit(CurrentUser user, int count, string? entity) => Run(nameof(GetAudit), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        return uow.AuditLogs.GetRecent(count, string.IsNullOrWhiteSpace(entity) ? null : entity).Select(a => a.ToDto()).ToList();
    });

    /// <summary>Historie příkazů konzole (Command) do auditu.</summary>
    public void RecordCommand(CurrentUser user, string name, bool success, string result) => Run(nameof(RecordCommand), uow =>
    {
        uow.AddEvent(new CommandExecutedEvent(user.Id, name, success, result));
        return Complete(uow);
    });
}
