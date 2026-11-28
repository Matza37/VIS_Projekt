using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Persistence;
using Npgsql;

namespace Drevovyroba.Data.Sql.Mappers;

/// <summary>
/// Předek SQL Data Mapperů. Mapper zná SQL a strukturu tabulek, doména o databázi neví nic.
/// Načtené objekty ukládá do Identity Map a registruje v Unit of Work pro sledování změn.
/// </summary>
internal abstract class SqlMapperBase<T>(SqlUnitOfWork uow) : ISqlMapper, IRepository<T> where T : BaseEntity
{
    protected SqlUnitOfWork Uow { get; } = uow;

    /// <summary>SELECT bez WHERE (sloupce hlavní tabulky, případně JOIN – CTI).</summary>
    protected abstract string SelectSql { get; }
    /// <summary>Název sloupce id v SELECTu (kvůli aliasům tabulek).</summary>
    protected virtual string IdColumn => "id";
    protected virtual string OrderBy => $"ORDER BY {IdColumn}";

    /// <summary>Vytvoří doménový objekt z řádku.</summary>
    protected abstract T Map(Row row);
    /// <summary>Dávkové načtení podřízených řádků (Dependent Mapping) pro nově načtené objekty.</summary>
    protected virtual void LoadDependents(IReadOnlyList<T> entities) { }
    /// <summary>Převod objektu na řádky tabulek (hlavní řádek první).</summary>
    public abstract IEnumerable<TableRow> ToRows(T entity);

    public IEnumerable<TableRow> ToRowsUntyped(BaseEntity entity) => ToRows((T)entity);

    public T? GetById(int id)
    {
        if (Uow.IdentityMap.TryGet<T>(id, out var cached)) return cached;
        return Find($"WHERE {IdColumn} = @id", P("id", id)).FirstOrDefault();
    }

    public IReadOnlyList<T> GetAll() => Find("");

    public void Add(T entity) => Uow.RegisterNew(entity);

    protected List<T> Find(string where, params NpgsqlParameter[] parameters) => FindSql($"{SelectSql} {where} {OrderBy}", parameters);

    protected List<T> FindSql(string sql, params NpgsqlParameter[] parameters)
    {
        var rows = Uow.Query(sql, parameters);
        var result = new List<T>(rows.Count);
        var fresh = new List<T>();
        foreach (var row in rows)
        {
            var id = row.Int("id");
            if (Uow.IdentityMap.TryGet<T>(id, out var existing)) { result.Add(existing); continue; }
            var entity = Map(row);
            entity.Id = id;
            Uow.IdentityMap.Add(id, entity);
            result.Add(entity);
            fresh.Add(entity);
        }
        if (fresh.Count > 0)
        {
            LoadDependents(fresh);
            foreach (var e in fresh) Uow.TrackLoaded(this, e);
        }
        return result;
    }

    protected static NpgsqlParameter P(string name, object? value) => SqlValue.Param(name, value);

    protected static TableRow Row(string table, BaseEntity entity) =>
        new TableRow(table, id => entity.Id = id).Set("id", (Func<object?>)(() => entity.Id));

    /// <summary>Cizí klíč na entitu, která může dostat Id až při vložení.</summary>
    protected static object? Fk(BaseEntity? e) => e is null ? null : (Func<object?>)(() => e.Id == 0 ? null : e.Id);

    protected static void SetTimestamps(BaseEntity e, Row r)
    {
        e.CreatedAt = r.Time("created_at");
        e.UpdatedAt = r["updated_at"] is DateTime u ? u : e.CreatedAt;
    }
}
