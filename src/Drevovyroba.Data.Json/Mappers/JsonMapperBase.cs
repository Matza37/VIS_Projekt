using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Data.Json.Mappers;

/// <summary>
/// Předek JSON Data Mapperů: převádí DTO záznamy (<typeparamref name="TRecord"/>) na doménové objekty a zpět.
/// Načtené objekty ukládá do Identity Map a registruje v Unit of Work pro sledování změn.
/// </summary>
internal abstract class JsonMapperBase<T, TRecord>(JsonUnitOfWork uow) : IJsonMapper, IRepository<T>
    where T : BaseEntity where TRecord : class, IJsonRecord
{
    protected JsonUnitOfWork Uow { get; } = uow;
    protected abstract string Table { get; }
    protected IEnumerable<TRecord> Records => Uow.Store.Table<TRecord>(Table);
    protected IEnumerable<TOther> RecordsOf<TOther>(string table) where TOther : IJsonRecord => Uow.Store.Table<TOther>(table);

    protected abstract T Map(TRecord record);
    public abstract IEnumerable<JsonEntry> ToRecords(T entity);
    public IEnumerable<JsonEntry> ToRecordsUntyped(BaseEntity entity) => ToRecords((T)entity);

    public T? GetById(int id)
    {
        if (Uow.IdentityMap.TryGet<T>(id, out var cached)) return cached;
        var r = Records.FirstOrDefault(x => x.Id == id);
        return r is null ? null : Load(r);
    }

    public IReadOnlyList<T> GetAll() => Find(_ => true);
    public void Add(T entity) => Uow.RegisterNew(entity);

    protected List<T> Find(Func<TRecord, bool> predicate) => Records.Where(predicate).OrderBy(r => r.Id).ToList().Select(Load).ToList();

    protected T Load(TRecord r)
    {
        if (Uow.IdentityMap.TryGet<T>(r.Id, out var existing)) return existing;
        var entity = Map(r);
        entity.Id = r.Id;
        Uow.IdentityMap.Add(r.Id, entity);
        Uow.TrackLoaded(this, entity);
        return entity;
    }

    protected static JsonEntry Entry(string table, IJsonRecord record, BaseEntity entity) => new(table, record, id => entity.Id = id);
    protected static int? Id(BaseEntity? e) => e?.Id;
    protected static T2 Parse<T2>(string s) where T2 : struct, Enum => Enum.Parse<T2>(s);

    protected static Address? Addr(string? street, string? city, string? zip) =>
        street is null || city is null || zip is null ? null : new Address(street, city, zip);
}
