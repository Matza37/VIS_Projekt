using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.External;

namespace Drevovyroba.Infrastructure.External;

/// <summary>Service Stub SMS/E-mail brány – zprávu jen zapíše do technického logu a do paměti.</summary>
public sealed class NotificationSenderStub(IAppLogger logger) : INotificationSender
{
    public static readonly ConcurrentQueue<string> Sent = new();
    public string Mode => "STUB";

    public void Send(Channel channel, string recipient, string text)
    {
        var line = $"{DateTime.Now:HH:mm:ss} {channel} → {recipient}: {text}";
        Sent.Enqueue(line);
        while (Sent.Count > 50) Sent.TryDequeue(out _);
        logger.Info("NotificationSenderStub", line);
    }
}

/// <summary>Simulované externí SMS/e-mail API (přijímá vlastní JSON formát).</summary>
public sealed class FakeSmsApi
{
    private int _id;
    public string Post(string payload)
    {
        var req = JsonNode.Parse(payload)!;
        if (string.IsNullOrWhiteSpace((string?)req["to"])) return """{"status":"error","error":"missing recipient"}""";
        return new JsonObject { ["status"] = "queued", ["messageId"] = $"MSG-{Interlocked.Increment(ref _id):00000}" }.ToJsonString();
    }
}

/// <summary>Mapper – doménová zpráva ↔ formát externí SMS brány.</summary>
public static class MessageMapper
{
    public static string ToPayload(Channel channel, string recipient, string text) =>
        new JsonObject { ["channel"] = channel == Channel.Sms ? "sms" : "email", ["to"] = recipient, ["body"] = text, ["sender"] = "Drevovyroba" }.ToJsonString();

    public static (bool Ok, string Info) FromResponse(string json)
    {
        var o = JsonNode.Parse(json)!;
        return ((string?)o["status"] == "queued", (string?)o["messageId"] ?? (string?)o["error"] ?? "");
    }
}

/// <summary>Gateway – odeslání zprávy přes externí SMS/E-mail bránu.</summary>
public sealed class SmsEmailGateway(FakeSmsApi api, IAppLogger logger) : INotificationSender
{
    public string Mode => "GATEWAY";

    public void Send(Channel channel, string recipient, string text)
    {
        var (ok, info) = MessageMapper.FromResponse(api.Post(MessageMapper.ToPayload(channel, recipient, text)));
        var line = $"{DateTime.Now:HH:mm:ss} {channel} → {recipient} [{(ok ? info : "CHYBA " + info)}]: {text}";
        NotificationSenderStub.Sent.Enqueue(line);
        logger.Info("SmsEmailGateway", line);
    }
}

/// <summary>Přepínač STUB / GATEWAY pro obě externí služby (menu Diagnostika).</summary>
public sealed class ExternalServices(IAppLogger logger, bool useGateway) : IDistanceService, INotificationSender
{
    private readonly IDistanceService _distanceStub = new DistanceServiceStub();
    private readonly IDistanceService _distanceGateway = new DistanceGateway(new FakeMapApi());
    private readonly INotificationSender _senderStub = new NotificationSenderStub(logger);
    private readonly INotificationSender _senderGateway = new SmsEmailGateway(new FakeSmsApi(), logger);

    public bool UseGateway { get; private set; } = useGateway;
    public string Mode => UseGateway ? "GATEWAY" : "STUB";
    public void Toggle() => UseGateway = !UseGateway;

    public DistanceQuote GetDistance(Address address) => (UseGateway ? _distanceGateway : _distanceStub).GetDistance(address);
    public void Send(Channel channel, string recipient, string text) => (UseGateway ? _senderGateway : _senderStub).Send(channel, recipient, text);
}
