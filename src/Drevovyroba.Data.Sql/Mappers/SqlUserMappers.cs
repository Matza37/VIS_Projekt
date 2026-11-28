using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Data.Sql.Mappers;

/// <summary>
/// Class Table Inheritance: společné sloupce v user_accounts, specifické v customers / employees (sdílené id).
/// </summary>
internal abstract class SqlUserMapperBase<T>(SqlUnitOfWork uow) : SqlMapperBase<T>(uow) where T : UserAccount
{
    protected abstract string SubTable { get; }

    protected override string SelectSql =>
        $"SELECT s.*, u.id, u.login, u.password_hash, u.password_salt, u.role, u.created_at, u.updated_at " +
        $"FROM user_accounts u JOIN {SubTable} s ON s.id = u.id";
    protected override string IdColumn => "u.id";

    protected static void MapAccount(UserAccount a, Row r)
    {
        a.Login = r.StrN("login");
        a.PasswordHash = r.StrN("password_hash");
        a.PasswordSalt = r.StrN("password_salt");
        a.Role = r.Enum<Role>("role");
        SetTimestamps(a, r);
    }

    protected static TableRow AccountRow(UserAccount a) => Row("user_accounts", a)
        .Set("login", a.Login).Set("password_hash", a.PasswordHash).Set("password_salt", a.PasswordSalt)
        .Set("role", a.Role.ToString()).Set("created_at", a.CreatedAt).Set("updated_at", a.UpdatedAt);

    protected TableRow SubRow(UserAccount a) =>
        new TableRow(SubTable) { IdFromParent = true }.Set("id", (Func<object?>)(() => a.Id));

    internal static Address? Addr(Row r, string prefix = "")
    {
        var street = r.StrN(prefix + "street");
        var city = r.StrN(prefix + "city");
        var zip = r.StrN(prefix + "zip");
        return street is null || city is null || zip is null ? null : new Address(street, city, zip);
    }
}

internal sealed class SqlCustomerMapper(SqlUnitOfWork uow) : SqlUserMapperBase<Customer>(uow), ICustomerRepository
{
    protected override string SubTable => "customers";

    protected override Customer Map(Row r)
    {
        var c = new Customer
        {
            FirstName = r.Str("first_name"), LastName = r.Str("last_name"), Email = r.Str("email"),
            Phone = r.StrN("phone"), Address = Addr(r)
        };
        MapAccount(c, r);
        return c;
    }

    public override IEnumerable<TableRow> ToRows(Customer c)
    {
        yield return AccountRow(c);
        yield return SubRow(c).Set("first_name", c.FirstName).Set("last_name", c.LastName).Set("email", c.Email)
            .Set("phone", c.Phone).Set("street", c.Address?.Street).Set("city", c.Address?.City).Set("zip", c.Address?.Zip);
    }

    public Customer? GetByEmail(string email) => Find("WHERE s.email = @email", P("email", email.ToLowerInvariant())).FirstOrDefault();
    public Customer? GetByLogin(string login) => Find("WHERE u.login = @login", P("login", login)).FirstOrDefault();
}

internal sealed class SqlEmployeeMapper(SqlUnitOfWork uow) : SqlUserMapperBase<Employee>(uow), IEmployeeRepository
{
    protected override string SubTable => "employees";

    protected override Employee Map(Row r)
    {
        var e = new Employee { FirstName = r.Str("first_name"), LastName = r.Str("last_name"), Phone = r.StrN("phone"), Active = r.Bool("active") };
        MapAccount(e, r);
        return e;
    }

    public override IEnumerable<TableRow> ToRows(Employee e)
    {
        yield return AccountRow(e);
        yield return SubRow(e).Set("first_name", e.FirstName).Set("last_name", e.LastName).Set("phone", e.Phone).Set("active", e.Active);
    }

    public Employee? GetByLogin(string login) => Find("WHERE u.login = @login", P("login", login)).FirstOrDefault();
    public IReadOnlyList<Employee> GetByRole(Role role) => Find("WHERE u.role = @role", P("role", role.ToString()));
}
