using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.External;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Domain.Events;

/// <summary>Zapisuje auditní záznamy (zapíší se jen při úspěšném uložení – jsou ve stejné Unit of Work).</summary>
public sealed class AuditObserver(IClock clock) : IDomainEventObserver
{
    public void Handle(DomainEvent e, IUnitOfWork uow)
    {
        foreach (var a in e.Audit)
            uow.AuditLogs.Add(new AuditLog(e.UserId, a.Action, a.Entity, a.Target, a.OldValue, a.NewValue, clock.Now));
    }
}

/// <summary>Vytváří notifikace pro vlastníka (UC-24).</summary>
public sealed class OwnerNotificationObserver : IDomainEventObserver
{
    public void Handle(DomainEvent e, IUnitOfWork uow)
    {
        if (e.OwnerAlert is { } alert)
            uow.Notifications.Add(new Notification(null, alert.Severity, alert.Text));
    }
}

/// <summary>Posílá zprávy zákazníkům přes SMS/E-mail bránu – až po úspěšném Commit. Každá zpráva = řádek communication_logs.</summary>
public sealed class CustomerNotificationObserver(INotificationSender sender, IClock clock) : IDomainEventObserver
{
    public void Handle(DomainEvent e, IUnitOfWork uow)
    {
        foreach (var m in e.CustomerMessages)
        {
            var channel = m.Customer.Phone is not null ? Channel.Sms : Channel.Email;
            var recipient = (channel == Channel.Sms ? m.Order?.ContactPhone ?? m.Customer.Phone : m.Customer.Email) ?? m.Customer.Email;
            uow.CommunicationLogs.Add(new CommunicationLog(m.Customer, m.Order, channel, m.Text, clock.Now));
            uow.AfterCommit(() => sender.Send(channel, recipient, m.Text));
        }
    }
}
