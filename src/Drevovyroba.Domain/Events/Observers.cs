using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.External;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Domain.Events;

public sealed class AuditObserver(IClock clock) : IDomainEventObserver
{
    public void Handle(DomainEvent e, IUnitOfWork uow)
    {
        foreach (var a in e.Audit)
            uow.AuditLogs.Add(new AuditLog(e.UserId, a.Action, a.Entity, a.Target, a.OldValue, a.NewValue, clock.Now));
    }
}

public sealed class OwnerNotificationObserver : IDomainEventObserver
{
    public void Handle(DomainEvent e, IUnitOfWork uow)
    {
        if (e.OwnerAlert is { } alert)
            uow.Notifications.Add(new Notification(null, alert.Severity, alert.Text));
    }
}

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
