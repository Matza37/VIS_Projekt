using System.Security.Cryptography;
using System.Text;
using Drevovyroba.Domain.Common;

namespace Drevovyroba.Domain.Security;

public static class PasswordHasher
{
    public const int MinLength = 8;

    public static string GenerateSalt() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    public static string GetHash(string password, string salt) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(salt + password))).ToLowerInvariant();

    public static bool IsPasswordValid(string password, string? hash, string? salt) =>
        hash is not null && salt is not null &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(GetHash(password, salt)), Encoding.ASCII.GetBytes(hash));

    public static void EnsureStrong(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            throw new DomainException($"Heslo musí mít alespoň {MinLength} znaků.");
    }
}

public sealed record CurrentUser(int? Id, string Login, Role Role, string DisplayName)
{
    public static readonly CurrentUser System = new(null, "system", Role.Owner, "Čas (systém)");
    public bool IsOwner => Role == Role.Owner;
}

public static class AuthorizationService
{
    public static CurrentUser Require(CurrentUser? user, params Role[] roles)
    {
        if (user is null) throw new AuthorizationException("Nejste přihlášen.");
        if (user.Role == Role.Owner || roles.Contains(user.Role)) return user;
        throw new AuthorizationException();
    }
}
