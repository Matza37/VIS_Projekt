using Drevovyroba.Domain.Common;

namespace Drevovyroba.Domain.Model;

/// <summary>
/// Uživatelský účet – předek zákazníka a zaměstnance
/// (v DB Class Table Inheritance: user_accounts + customers / employees).
/// </summary>
public abstract class UserAccount : BaseEntity
{
    public string? Login { get; internal set; }
    public string? PasswordHash { get; internal set; }
    public string? PasswordSalt { get; internal set; }
    public Role Role { get; internal set; }

    public bool HasAccount => Login is not null && PasswordHash is not null;
    public abstract string DisplayName { get; }

    /// <summary>Vlastník smí vše, ostatní jen svou roli.</summary>
    public bool HasRole(Role role) => Role == role || Role == Role.Owner;

    internal void SetCredentials(string login, string hash, string salt)
    {
        Login = login;
        PasswordHash = hash;
        PasswordSalt = salt;
        MarkUpdated();
    }
}

public class Customer : UserAccount
{
    public string FirstName { get; internal set; } = "";
    public string LastName { get; internal set; } = "";
    public string Email { get; internal set; } = "";
    public string? Phone { get; internal set; }
    public Address? Address { get; internal set; }

    public bool IsRegistered => HasAccount;
    public override string DisplayName => $"{FirstName} {LastName}";

    internal Customer() { Role = Role.Customer; }

    public Customer(string firstName, string lastName, string email, string? phone, Address? address) : this()
    {
        SetName(firstName, lastName);
        email = (email ?? "").Trim().ToLowerInvariant();
        if (!email.Contains('@') || email.Length < 5) throw new DomainException("Neplatný e-mail.");
        Email = email;
        Phone = NormalizePhone(phone);
        Address = address;
    }

    /// <summary>UC-26: doplnění účtu (i neregistrovanému zákazníkovi se stejným e-mailem).</summary>
    public void Register(string passwordHash, string passwordSalt)
    {
        if (IsRegistered) throw new DomainException("Účet s tímto e-mailem již existuje.");
        SetCredentials(Email, passwordHash, passwordSalt);
    }

    /// <summary>UC-03: úprava jména, telefonu a adresy.</summary>
    public void UpdateProfile(string firstName, string lastName, string? phone, Address? address)
    {
        SetName(firstName, lastName);
        Phone = NormalizePhone(phone);
        Address = address;
        MarkUpdated();
    }

    private void SetName(string firstName, string lastName)
    {
        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName))
            throw new DomainException("Jméno a příjmení jsou povinné.");
        FirstName = firstName.Trim();
        LastName = lastName.Trim();
    }

    internal static string? NormalizePhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var p = phone.Replace(" ", "").Trim();
        if (p.Length < 9 || p.Length > 16 || !p.TrimStart('+').All(char.IsDigit))
            throw new DomainException("Neplatné telefonní číslo.");
        return p;
    }
}

public class Employee : UserAccount
{
    public string FirstName { get; internal set; } = "";
    public string LastName { get; internal set; } = "";
    public string? Phone { get; internal set; }
    public bool Active { get; internal set; } = true;

    public override string DisplayName => $"{FirstName} {LastName}";

    internal Employee() { }

    public Employee(string firstName, string lastName, string? phone, Role role)
    {
        if (role == Role.Customer) throw new DomainException("Zaměstnanec nemůže mít roli zákazníka.");
        FirstName = firstName;
        LastName = lastName;
        Phone = phone;
        Role = role;
    }

    /// <summary>UC-04: přidělení přihlašovacích údajů zaměstnanci.</summary>
    public void AssignAccount(string login, string passwordHash, string passwordSalt)
    {
        if (string.IsNullOrWhiteSpace(login)) throw new DomainException("Login je povinný.");
        SetCredentials(login.Trim(), passwordHash, passwordSalt);
    }
}
