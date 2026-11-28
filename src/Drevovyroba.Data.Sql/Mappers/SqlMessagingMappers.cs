using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Data.Sql.Mappers;

internal sealed class SqlNotificationMapper(SqlUnitOfWork uow) : SqlMapperBase<Notification>(uow), INotificationRepository
{
    protected override string SelectSql => "SELECT * FROM notifications";

    protected override Notification Map(Row r) => new()
    {
        RecipientId = r.IntN("recipient_id"), Severity = r.Enum<Severity>("severity"), Text = r.Str("text"), Read = r.Bool("is_read"),
        CreatedAt = r.Time("created_at"), UpdatedAt = r.Time("created_at")
    };

    public override IEnumerable<TableRow> ToRows(Notification n)
    {
        yield return Row("notifications", n).Set("recipient_id", n.RecipientId).Set("severity", n.Severity.ToString())
            .Set("text", n.Text).Set("is_read", n.Read).Set("created_at", n.CreatedAt);
    }

    public IReadOnlyList<Notification> GetForRecipient(int employeeId, bool unreadOnly) =>
        Find("WHERE (recipient_id IS NULL OR recipient_id = @e) AND (@all OR is_read = false)", P("e", employeeId), P("all", !unreadOnly));
}

internal sealed class SqlCommunicationLogMapper(SqlUnitOfWork uow) : SqlMapperBase<CommunicationLog>(uow), ICommunicationLogRepository
{
    protected override string SelectSql => "SELECT * FROM communication_logs";

    protected override CommunicationLog Map(Row r) => new(r.Int("customer_id"), r.IntN("order_id"))
    {
        Channel = r.Enum<Channel>("channel"), Text = r.Str("text"), SentAt = r.Time("sent_at"),
        CreatedAt = r.Time("sent_at"), UpdatedAt = r.Time("sent_at")
    };

    public override IEnumerable<TableRow> ToRows(CommunicationLog c)
    {
        yield return Row("communication_logs", c).Set("customer_id", (Func<object?>)(() => c.CustomerId))
            .Set("order_id", (Func<object?>)(() => c.OrderId)).Set("channel", c.Channel.ToString()).Set("text", c.Text).Set("sent_at", c.SentAt);
    }

    public IReadOnlyList<CommunicationLog> GetByOrder(int orderId) => Find("WHERE order_id = @o", P("o", orderId));
}

internal sealed class SqlAuditLogMapper(SqlUnitOfWork uow) : SqlMapperBase<AuditLog>(uow), IAuditLogRepository
{
    protected override string SelectSql => "SELECT * FROM audit_logs";

    protected override AuditLog Map(Row r) => new(r.IntN("entity_id"))
    {
        UserId = r.IntN("user_id"), Action = r.Str("action"), Entity = r.Str("entity"), OldValue = r.StrN("old_value"),
        NewValue = r.StrN("new_value"), Timestamp = r.Time("timestamp"), CreatedAt = r.Time("timestamp"), UpdatedAt = r.Time("timestamp")
    };

    public override IEnumerable<TableRow> ToRows(AuditLog a)
    {
        yield return Row("audit_logs", a).Set("user_id", a.UserId).Set("action", a.Action).Set("entity", a.Entity)
            .Set("entity_id", (Func<object?>)(() => a.EntityId)).Set("old_value", a.OldValue).Set("new_value", a.NewValue)
            .Set("timestamp", a.Timestamp);
    }

    public IReadOnlyList<AuditLog> GetRecent(int count, string? entity = null) => entity is null
        ? FindSql($"{SelectSql} ORDER BY id DESC LIMIT @n", P("n", count))
        : FindSql($"{SelectSql} WHERE entity = @e ORDER BY id DESC LIMIT @n", P("e", entity), P("n", count));
}

/// <summary>Číselné řady dokladů – atomická inkrementace v rámci transakce Unit of Work.</summary>
internal sealed class SqlSequenceGateway(SqlUnitOfWork uow) : ISequenceRepository
{
    public int Next(string name, int year) => Convert.ToInt32(uow.Scalar(
        "INSERT INTO sequences (name, year, last_value) VALUES (@n, @y, 1) " +
        "ON CONFLICT (name, year) DO UPDATE SET last_value = sequences.last_value + 1 RETURNING last_value",
        SqlValue.Param("n", name), SqlValue.Param("y", year)));
}
