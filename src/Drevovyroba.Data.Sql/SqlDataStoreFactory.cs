using System.Reflection;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Data.Sql;

/// <summary>Konkrétní továrna (Abstract Factory) pro úložiště PostgreSQL.</summary>
public sealed class SqlDataStoreFactory : IDataStoreFactory
{
    private readonly DbConnectionFactory _connections;

    public SqlDataStoreFactory(string connectionString) => _connections = DbConnectionFactory.Initialize(connectionString);

    public string Name => "SQL";

    public IUnitOfWork CreateUnitOfWork() => new SqlUnitOfWork(_connections);

    public void InitializeSchema(bool drop)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("schema.sql")
            ?? throw new InvalidOperationException("Chybí vložený soubor schema.sql.");
        using var reader = new StreamReader(stream);
        var schema = reader.ReadToEnd();
        using var conn = _connections.Open();
        using var tx = conn.BeginTransaction();
        if (drop)
            using (var cmd = new Npgsql.NpgsqlCommand("DROP SCHEMA public CASCADE; CREATE SCHEMA public;", conn, tx)) cmd.ExecuteNonQuery();
        using (var cmd = new Npgsql.NpgsqlCommand(schema, conn, tx)) cmd.ExecuteNonQuery();
        tx.Commit();
    }

    public bool HasData()
    {
        using var conn = _connections.Open();
        using var cmd = new Npgsql.NpgsqlCommand("SELECT to_regclass('public.user_accounts') IS NOT NULL", conn);
        if (cmd.ExecuteScalar() is not true) return false;
        using var count = new Npgsql.NpgsqlCommand("SELECT count(*) FROM user_accounts", conn);
        return Convert.ToInt64(count.ExecuteScalar()) > 0;
    }

    public IReadOnlyList<string> GetCommandLog(int count) => SqlCommandLog.Last(count);
}
