using Drevovyroba.Domain.Common;

namespace Drevovyroba.Domain.Model;

/// <summary>Upozornění pro zaměstnance (příjemce null = všichni vlastníci).</summary>
public class Notification : BaseEntity
{
    public int? RecipientId { get; internal set; }
    public Severity Severity { get; internal set; }
    public string Text { get; internal set; } = "";
    public bool Read { get; internal set; }

    internal Notification() { }

    public Notification(int? recipientId, Severity severity, string text)
    {
        RecipientId = recipientId;
        Severity = severity;
        Text = text.Length > 500 ? text[..500] : text;
    }

    public void MarkRead() { Read = true; MarkUpdated(); }
}

/// <summary>Záznam o zprávě odeslané zákazníkovi (SMS / e-mail).</summary>
public class CommunicationLog : BaseEntity
{
    private int _customerId;
    private int? _orderId;

    public Customer? Customer { get; internal set; }
    public Order? Order { get; internal set; }
    public Channel Channel { get; internal set; }
    public string Text { get; internal set; } = "";
    public DateTime SentAt { get; internal set; }

    public int CustomerId => Customer?.Id ?? _customerId;
    public int? OrderId => Order?.Id ?? _orderId;

    internal CommunicationLog() { }

    internal CommunicationLog(int customerId, int? orderId) { _customerId = customerId; _orderId = orderId; }

    public CommunicationLog(Customer customer, Order? order, Channel channel, string text, DateTime sentAt)
    {
        Customer = customer;
        Order = order;
        Channel = channel;
        Text = text.Length > 500 ? text[..500] : text;
        SentAt = sentAt;
    }
}

/// <summary>Auditní záznam (bez omezení doby uchování).</summary>
public class AuditLog : BaseEntity
{
    private int? _entityId;

    public int? UserId { get; internal set; }
    public string Action { get; internal set; } = "";
    public string Entity { get; internal set; } = "";
    /// <summary>Cílová entita – u nově vkládaných entit se Id doplní až při uložení.</summary>
    public BaseEntity? Target { get; internal set; }
    public int? EntityId => Target?.Id ?? _entityId;
    public string? OldValue { get; internal set; }
    public string? NewValue { get; internal set; }
    public DateTime Timestamp { get; internal set; }

    internal AuditLog() { }
    internal AuditLog(int? entityId) { _entityId = entityId; }

    public AuditLog(int? userId, string action, string entity, BaseEntity? target, string? oldValue, string? newValue, DateTime timestamp)
    {
        UserId = userId;
        Action = action;
        Entity = entity;
        Target = target;
        OldValue = Trim(oldValue);
        NewValue = Trim(newValue);
        Timestamp = timestamp;
    }

    private static string? Trim(string? s) => s is { Length: > 500 } ? s[..500] : s;
}
