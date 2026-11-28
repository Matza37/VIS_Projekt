using System.Collections.Concurrent;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Domain.Events;
using Drevovyroba.Domain.External;
using Drevovyroba.Domain.Persistence;
using Drevovyroba.Domain.Pricing;
using Drevovyroba.Domain.Scheduling;
using Drevovyroba.Domain.Security;

namespace Drevovyroba.Domain.Services;

/// <summary>Společné závislosti aplikačních služeb (předává je kompozice v UI).</summary>
public sealed class ServiceContext
{
    public required IDataStoreFactory DataStore { get; init; }
    public required IClock Clock { get; init; }
    public required IDistanceService Distance { get; init; }
    public required DomainEventPublisher Publisher { get; init; }
    public required IAppLogger Logger { get; init; }
    public DeliveryEstimator Estimator { get; init; } = new();
    public PriceCalculator Prices { get; init; } = new();
    public QuoteCache Quotes { get; } = new();
}

/// <summary>
/// Layer Supertype pro aplikační služby (Service Layer / Facade).
/// Každá metoda: autorizace → validace → práce s doménou přes Unit of Work → události → Commit → DTO.
/// </summary>
public abstract class ApplicationService(ServiceContext context)
{
    protected ServiceContext Context { get; } = context;
    protected IClock Clock => Context.Clock;
    protected DateOnly Today => DateOnly.FromDateTime(Clock.Now);

    /// <summary>Spustí operaci v nové Unit of Work; technické chyby zaloguje a vrátí bezpečnou hlášku.</summary>
    protected T Run<T>(string operation, Func<IUnitOfWork, T> work)
    {
        try
        {
            using var uow = Context.DataStore.CreateUnitOfWork();
            return work(uow);
        }
        catch (DomainException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Context.Logger.Error(operation, ex);
            throw new DomainException("Operaci se nepodařilo dokončit kvůli technické chybě. Podrobnosti jsou v technickém logu.");
        }
    }

    /// <summary>Zpracuje události (pozorovatelé), uloží Unit of Work a provede akce po uložení (odeslání zpráv).</summary>
    protected CommitResult Complete(IUnitOfWork uow)
    {
        for (var events = uow.DequeueEvents(); events.Count > 0; events = uow.DequeueEvents())
            foreach (var e in events) Context.Publisher.Publish(e, uow);

        var result = uow.Commit();

        foreach (var action in uow.DequeueAfterCommitActions())
        {
            try { action(); }
            catch (Exception ex) { Context.Logger.Error("AfterCommit", ex); }
        }
        return result;
    }

    protected static OperationResult Result(string message, CommitResult commit, IEnumerable<string>? warnings = null) =>
        new(message, commit.Changes, warnings?.ToList() ?? []);
}

/// <summary>Singleton – číslování dokladů OBJ-RRRR-NNNN a PR-RRRR-NNN (čítač v úložišti přežije restart).</summary>
public sealed class DocumentNumberGenerator
{
    private static readonly Lazy<DocumentNumberGenerator> _instance = new(() => new DocumentNumberGenerator());
    public static DocumentNumberGenerator Instance => _instance.Value;
    private DocumentNumberGenerator() { }

    public string NextOrderNumber(IUnitOfWork uow, int year) => $"OBJ-{year}-{uow.Sequences.Next("OBJ", year):0000}";
    public string NextTaskNumber(IUnitOfWork uow, int year) => $"PR-{year}-{uow.Sequences.Next("PR", year):000}";
}

/// <summary>Kalkulace UC-01 uložené v paměti na 30 minut (quoteId → požadavek).</summary>
public sealed class QuoteCache
{
    public static readonly TimeSpan Validity = TimeSpan.FromMinutes(30);
    private readonly ConcurrentDictionary<Guid, CachedQuote> _quotes = new();

    public sealed record CachedQuote(QuoteRequestDto Request, CurrentUser User, OrderQuoteDto Quote, DateTime ExpiresAt);

    public void Store(CachedQuote quote)
    {
        foreach (var old in _quotes.Where(q => q.Value.ExpiresAt < DateTime.Now).Select(q => q.Key).ToList()) _quotes.TryRemove(old, out _);
        _quotes[quote.Quote.QuoteId] = quote;
    }

    public CachedQuote? Get(Guid id) => _quotes.TryGetValue(id, out var q) && q.ExpiresAt >= DateTime.Now ? q : null;
    public void Remove(Guid id) => _quotes.TryRemove(id, out _);
}
