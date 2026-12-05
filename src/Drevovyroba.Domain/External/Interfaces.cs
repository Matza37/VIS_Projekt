using Drevovyroba.Domain.Common;

namespace Drevovyroba.Domain.External;

public interface IClock
{
    DateTime Now { get; }
    DateOnly Today => DateOnly.FromDateTime(Now);
}

public interface IDistanceService
{
    string Mode { get; }
    DistanceQuote GetDistance(Address address);
}

public interface INotificationSender
{
    string Mode { get; }
    void Send(Channel channel, string recipient, string text);
}

public interface IAppLogger
{
    void Info(string operation, string message);
    void Error(string operation, Exception exception);
}
