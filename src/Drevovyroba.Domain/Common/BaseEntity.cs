namespace Drevovyroba.Domain.Common;

/// <summary>
/// Layer Supertype – společný předek všech entit.
/// Identity Field: <see cref="Id"/> odpovídá primárnímu klíči v úložišti (0 = zatím neuloženo).
/// </summary>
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

    /// <summary>Označí entitu jako změněnou (aktualizuje časové razítko).</summary>
    public void MarkUpdated() => UpdatedAt = DomainTime.Now;
}

/// <summary>
/// Přístup k aktuálnímu (případně simulovanému) času pro doménové objekty.
/// Hodnotu nastavuje aplikace podle <see cref="External.IClock"/>.
/// </summary>
public static class DomainTime
{
    private static Func<DateTime> _now = () => DateTime.Now;
    public static DateTime Now => _now();
    public static DateOnly Today => DateOnly.FromDateTime(_now());
    public static void Use(Func<DateTime> now) => _now = now;
}
