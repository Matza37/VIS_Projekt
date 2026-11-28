using Drevovyroba.Domain.Common;

namespace Drevovyroba.Domain.External;

/// <summary>Zdroj času – umožňuje v diagnostice nastavit simulovaný čas.</summary>
public interface IClock
{
    DateTime Now { get; }
    DateOnly Today => DateOnly.FromDateTime(Now);
}

/// <summary>Mapová služba (sekundární aktor). Implementace: Service Stub nebo Gateway.</summary>
public interface IDistanceService
{
    string Mode { get; }
    DistanceQuote GetDistance(Address address);
}

/// <summary>SMS/E-mail brána (sekundární aktor). Implementace: Service Stub nebo Gateway.</summary>
public interface INotificationSender
{
    string Mode { get; }
    void Send(Channel channel, string recipient, string text);
}

/// <summary>Technický log (soubor). Do UI se dostává jen bezpečná hláška.</summary>
public interface IAppLogger
{
    void Info(string operation, string message);
    void Error(string operation, Exception exception);
}
