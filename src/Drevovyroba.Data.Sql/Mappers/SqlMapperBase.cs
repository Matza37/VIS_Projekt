using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Persistence;
using Npgsql;

namespace Drevovyroba.Data.Sql.Mappers;

internal abstract class SqlMapperBase<T>(SqlUnitOfWork uow) : ISqlMapper, IRepository<T> where T : BaseEntity
{
    protected SqlUnitOfWork Uow { get; } = uow;

    protected abstract string SelectSql { get; }
    protected virtual string IdColumn => "id";
    protected virtual string OrderBy => $"ORDER BY {IdColumn}";

    protected abstract T Map(Row row);
    protected virtual void LoadDependents(IReadOnlyList<T> entities) { }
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

    protected static object? Fk(BaseEntity? e) => e is null ? null : (Func<object?>)(() => e.Id == 0 ? null : e.Id);

    protected static void SetTimestamps(BaseEntity e, Row r)
    {
        e.CreatedAt = r.Time("created_at");
        e.UpdatedAt = r["updated_at"] is DateTime u ? u : e.CreatedAt;
    }
}
