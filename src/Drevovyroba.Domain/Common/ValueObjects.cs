using System.Globalization;
using System.Text.RegularExpressions;

namespace Drevovyroba.Domain.Common;

// Value Object – neměnné objekty porovnávané podle hodnot (C# record).

/// <summary>Peněžní částka v CZK (s DPH).</summary>
public sealed record Money
{
    public decimal Amount { get; }
    public string Currency { get; }

    public Money(decimal amount, string currency = "CZK")
    {
        if (amount < 0) throw new DomainException("Částka nesmí být záporná.");
        Amount = decimal.Round(amount, 2);
        Currency = currency;
    }

    public static Money Zero => new(0);
    public Money Add(Money other) => new(Amount + other.Amount, Currency);
    public Money Subtract(Money other) => new(Math.Max(0, Amount - other.Amount), Currency);
    public Money Multiply(decimal factor) => new(Amount * factor, Currency);
    public Money Percent(decimal percent) => new(Amount * percent / 100m, Currency);

    public override string ToString() => Amount.ToString("N2", CultureInfo.GetCultureInfo("cs-CZ")) + " Kč";
}

/// <summary>Množství v kilogramech (interní jednotka skladu).</summary>
public readonly record struct Quantity
{
    public decimal Kg { get; }

    public Quantity(decimal kg)
    {
        if (kg < 0) throw new DomainException("Množství nesmí být záporné.");
        Kg = decimal.Round(kg, 1);
    }

    public static Quantity Zero => new(0);
    public Quantity Add(Quantity other) => new(Kg + other.Kg);
    public Quantity Subtract(Quantity other) => new(Kg - other.Kg);
    public Quantity Min(Quantity other) => Kg <= other.Kg ? this : other;
    public override string ToString() => Kg.ToString("N1", CultureInfo.GetCultureInfo("cs-CZ")) + " kg";
}

/// <summary>Adresa (Embedded Value v tabulkách customers, orders, suppliers).</summary>
public sealed partial record Address
{
    public string Street { get; }
    public string City { get; }
    public string Zip { get; }

    public Address(string street, string city, string zip)
    {
        street = (street ?? "").Trim();
        city = (city ?? "").Trim();
        zip = (zip ?? "").Replace(" ", "").Trim();
        if (street.Length == 0) throw new DomainException("Ulice a číslo popisné jsou povinné.");
        if (city.Length == 0) throw new DomainException("Obec je povinná.");
        if (!ZipRegex().IsMatch(zip)) throw new DomainException("PSČ musí mít 5 číslic.");
        Street = street;
        City = city;
        Zip = zip;
    }

    public override string ToString() => $"{Street}, {Zip[..3]} {Zip[3..]} {City}";

    [GeneratedRegex(@"^\d{5}$")]
    private static partial Regex ZipRegex();
}

/// <summary>Rozměry polínek (Embedded Value v order_items) – délka polen a max. šířka štěpiny.</summary>
public sealed record LogDimensions
{
    public int LengthCm { get; }
    public int MaxSplitWidthCm { get; }

    public static readonly int[] AllowedLengths = [25, 33, 50];

    public LogDimensions(int lengthCm, int maxSplitWidthCm)
    {
        if (!AllowedLengths.Contains(lengthCm)) throw new DomainException("Délka polen musí být 25, 33 nebo 50 cm.");
        if (maxSplitWidthCm is < 5 or > 25) throw new DomainException("Šířka štěpiny musí být 5–25 cm.");
        LengthCm = lengthCm;
        MaxSplitWidthCm = maxSplitWidthCm;
    }

    public override string ToString() => $"délka {LengthCm} cm, štěpina do {MaxSplitWidthCm} cm";
}

/// <summary>Konfigurace dodání položky (Serialized LOB – v DB jako jsonb).</summary>
public sealed record DeliveryConfiguration
{
    public PackagingType Packaging { get; init; }
    public int? MaxMoisturePercent { get; init; }
    public string? UnloadingNote { get; init; }

    public DeliveryConfiguration(PackagingType packaging, int? maxMoisturePercent, string? unloadingNote)
    {
        if (maxMoisturePercent is < 10 or > 30) throw new DomainException("Maximální vlhkost musí být 10–30 %.");
        if (unloadingNote is { Length: > 200 }) throw new DomainException("Poznámka k vykládce může mít max. 200 znaků.");
        Packaging = packaging;
        MaxMoisturePercent = maxMoisturePercent;
        UnloadingNote = string.IsNullOrWhiteSpace(unloadingNote) ? null : unloadingNote.Trim();
    }

    public override string ToString()
    {
        var parts = new List<string> { Packaging.Text() };
        if (MaxMoisturePercent is { } m) parts.Add($"vlhkost do {m} %");
        if (UnloadingNote is { } n) parts.Add($"vykládka: {n}");
        return string.Join(", ", parts);
    }
}

/// <summary>Výsledek mapové služby: vzdálenost a doba jízdy.</summary>
public sealed record DistanceQuote(decimal Km, int DriveMinutes);

/// <summary>Odhad termínu dodání a jeho důvod (zobrazuje se zákazníkovi).</summary>
public sealed record DeliveryEstimate(DateOnly Date, string Reason, bool AtRisk = false);

/// <summary>Pomocné výpočty s kg.</summary>
public static class Kg
{
    /// <summary>Zaokrouhlí nahoru na celé stovky kg (doobjednávky, doplnění do minima).</summary>
    public static decimal CeilTo100(decimal kg) => kg <= 0 ? 0 : Math.Ceiling(kg / 100m) * 100m;

    public static string Format(decimal kg) => kg.ToString("N0", CultureInfo.GetCultureInfo("cs-CZ")) + " kg";
}
