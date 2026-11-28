using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.External;

namespace Drevovyroba.Infrastructure.External;

/// <summary>Service Stub mapové služby – tabulka obcí, jinak 30 km; doba = km / 50 km/h.</summary>
public sealed class DistanceServiceStub : IDistanceService
{
    private static readonly Dictionary<string, decimal> Cities = new()
    {
        ["ostrava"] = 12, ["frydek-mistek"] = 25, ["havirov"] = 20, ["karvina"] = 30, ["opava"] = 45, ["novy jicin"] = 40
    };

    public string Mode => "STUB";

    public DistanceQuote GetDistance(Address address)
    {
        var km = Cities.TryGetValue(Normalize(address.City), out var d) ? d : 30m;
        return new DistanceQuote(km, (int)Math.Ceiling(km / 50m * 60m));
    }

    internal static string Normalize(string s)
    {
        var formD = s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in formD)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString().Replace(" - ", "-").Normalize(NormalizationForm.FormC);
    }
}

/// <summary>Simulované externí mapové API – vrací vlastní formát { distance_m, duration_s } podle PSČ.</summary>
public sealed class FakeMapApi
{
    public string GetRoute(string fromZip, string toZip)
    {
        var km = toZip[..3] switch
        {
            "700" or "701" or "702" or "703" or "704" or "705" or "706" or "708" or "709" or "710" or "711" or "712" or "713" or "720" or "721" or "722" or "723" or "724" or "725" => 12.4m,
            "738" or "739" => 25.3m,
            "736" => 20.1m,
            "733" or "734" or "735" => 29.8m,
            "746" or "747" => 44.6m,
            "741" or "742" => 39.7m,
            _ => 15m + int.Parse(toZip) % 70
        };
        var meters = (int)(km * 1000);
        var seconds = (int)(km / 50m * 3600m * 1.1m); // +10 % na provoz
        return new JsonObject { ["origin"] = fromZip, ["destination"] = toZip, ["distance_m"] = meters, ["duration_s"] = seconds, ["status"] = "OK" }.ToJsonString();
    }
}

/// <summary>Mapper – převod odpovědi externího API na doménový <see cref="DistanceQuote"/>.</summary>
public static class DistanceMapper
{
    public static DistanceQuote FromApi(string json)
    {
        var o = JsonNode.Parse(json)!.AsObject();
        if ((string?)o["status"] != "OK") throw new InvalidOperationException("Mapová služba vrátila chybu.");
        var km = Math.Round((int)o["distance_m"]! / 1000m, 1);
        var minutes = (int)Math.Ceiling((int)o["duration_s"]! / 60m);
        return new DistanceQuote(km, minutes);
    }
}

/// <summary>Gateway – zapouzdřuje přístup k externí mapové službě.</summary>
public sealed class DistanceGateway(FakeMapApi api) : IDistanceService
{
    public const string DepotZip = "73801"; // sklad firmy (Frýdek-Místek)
    public string Mode => "GATEWAY";
    public DistanceQuote GetDistance(Address address) => DistanceMapper.FromApi(api.GetRoute(DepotZip, address.Zip));
}
