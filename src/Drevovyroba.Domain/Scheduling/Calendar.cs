namespace Drevovyroba.Domain.Scheduling;

/// <summary>Pracovní dny Po–Pá (svátky se ignorují).</summary>
public static class WorkCalendar
{
    public static bool IsWorkingDay(DateOnly d) => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    public static DateOnly NextWorkingDay(DateOnly d) => AddWorkingDays(d, 1);

    public static DateOnly AddWorkingDays(DateOnly d, int days)
    {
        var result = d;
        var added = 0;
        while (added < days)
        {
            result = result.AddDays(1);
            if (IsWorkingDay(result)) added++;
        }
        return result;
    }
}

/// <summary>Pracovní doba (Value Object). Rozvoz 7:00–16:00, výroba 6:00–14:00.</summary>
public sealed record WorkingHours(TimeOnly Start, TimeOnly End)
{
    public static readonly WorkingHours Delivery = new(new TimeOnly(7, 0), new TimeOnly(16, 0));
    public static readonly WorkingHours Production = new(new TimeOnly(6, 0), new TimeOnly(14, 0));

    public const decimal ProductionHoursPerDay = 8m;
    public const decimal AverageSpeedKmh = 50m;
    public const int StopMinutes = 30;

    public bool Contains(DateTime time)
    {
        var t = TimeOnly.FromDateTime(time);
        return t >= Start && t <= End;
    }

    /// <summary>Doba jízdy v minutách při průměrné rychlosti 50 km/h.</summary>
    public static int DriveMinutes(decimal km) => (int)Math.Ceiling(km / AverageSpeedKmh * 60m);
}
