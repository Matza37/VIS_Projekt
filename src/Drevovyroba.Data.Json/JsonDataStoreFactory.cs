using Drevovyroba.Domain.Persistence;

namespace Drevovyroba.Data.Json;

public sealed class JsonDataStoreFactory(string directory) : IDataStoreFactory
{
    public string Directory { get; } = Path.GetFullPath(directory);
    public string Name => "JSON";

    public IUnitOfWork CreateUnitOfWork() => new JsonUnitOfWork(Directory);

    public void InitializeSchema(bool drop)
    {
        System.IO.Directory.CreateDirectory(Directory);
        if (drop) JsonFileStore.Clear(Directory);
    }

    public bool HasData() => File.Exists(Path.Combine(Directory, "user_accounts.json"));

    public IReadOnlyList<string> GetCommandLog(int count) =>
        [$"JSON úložiště nepoužívá SQL. Data jsou v souborech: {Directory}"];
}
