namespace Drevovyroba.Domain.Common;

public abstract class BaseEntity
{
    public int Id { get; internal set; }
    public DateTime CreatedAt { get; internal set; }
    public DateTime UpdatedAt { get; internal set; }

    public bool IsNew => Id == 0;

    protected BaseEntity()
    {
        CreatedAt = DomainTime.Now;
        UpdatedAt = CreatedAt;
    }

    public void MarkUpdated() => UpdatedAt = DomainTime.Now;
}

public static class DomainTime
{
    private static Func<DateTime> _now = () => DateTime.Now;
    public static DateTime Now => _now();
    public static DateOnly Today => DateOnly.FromDateTime(_now());
    public static void Use(Func<DateTime> now) => _now = now;
}
