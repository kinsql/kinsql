using System.Collections.Concurrent;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Structure;

namespace KinSQL.Desktop.Connections;

/// <summary>What is known of the tables of a server. It is asked once, when it is needed.</summary>
public sealed class Catalog(SqlSession session)
{
    private readonly ConcurrentDictionary<string, Task> _known = new();

    public string DefaultSchema => session.DefaultSchema;

    public Task<IReadOnlyList<string>> SchemasAsync() => Once("", () => session.ListSchemasAsync());

    public Task<IReadOnlyList<SchemaObject>> ObjectsAsync(string schema) => Once($"o\0{schema}", () => session.ListObjectsAsync(schema));

    public Task<TableInfo> TableAsync(string schema, string table) => Once($"t\0{schema}\0{table}", () => session.DescribeAsync(schema, table));

    /// <summary>Everything that a table or a view has.</summary>
    public Task<TableDetails> InspectAsync(SchemaObject item) => Once($"i\0{item.Schema}\0{item.Name}", () => session.InspectAsync(item));

    public Task<IReadOnlyList<DefinitionPart>> DefineAsync(SchemaObject item) => Once($"d\0{item.Schema}\0{item.Name}", () => session.DefineAsync(item));

    public Task<IReadOnlyList<Grant>> GrantsAsync(SchemaObject item) => Once($"g\0{item.Schema}\0{item.Name}", () => session.ListGrantsAsync(item));

    private int _version;

    /// <summary>The keys that refer to a table. It can take a while in a large server, so it can be stopped, and only a whole list is remembered.</summary>
    public async Task<IReadOnlyList<RowLink>> ReferringAsync(SchemaObject item, CancellationToken cancel)
    {
        var (key, version) = ($"r\0{item.Schema}\0{item.Name}", _version);
        if (_known.TryGetValue(key, out var known)) return await (Task<IReadOnlyList<RowLink>>)known;
        var links = await Task.Run(() => session.ListReferringAsync(item, cancel), cancel);
        // Something could have changed while it was being read.
        if (version == _version) _known.TryAdd(key, Task.FromResult(links));
        return links;
    }

    public IReadOnlyList<StoredKind> StoredKinds => session.StoredKinds;

    /// <summary>A list can be empty because of the permissions of the account.</summary>
    public bool HidesForbidden => session.HidesForbidden;

    public Task<IReadOnlyList<StoredObject>> StoredAsync(string schema, StoredKind kind, CancellationToken cancel) => Once($"s\0{schema}\0{kind}", () => session.ListStoredAsync(schema, kind, cancel));

    /// <summary>It is asked each time, so what is shown is what there is now.</summary>
    public Task<StoredDetails?> InspectStoredAsync(StoredObject item, CancellationToken cancel) => Task.Run(() => session.InspectStoredAsync(item, cancel), cancel);

    /// <summary>How many objects a search gives each time.</summary>
    public const int PageOfFound = 50;

    /// <summary>While the first letters are written. If it fails, the search will say why.</summary>
    public async Task PrepareSearchAsync(CancellationToken cancel)
    {
        try
        {
            await Task.Run(() => session.PrepareSearchAsync(cancel), cancel);
        }
        catch (Exception)
        {
            // Nobody waits for it.
        }
    }

    /// <summary>The server looks for them, and nothing of it is remembered.</summary>
    public Task<FoundPage> SearchAsync(string text, int offset, CancellationToken cancel) => Task.Run(() => session.SearchAsync(text, offset, PageOfFound, cancel), cancel);

    /// <summary>It changes all the time, so it is asked each time.</summary>
    public Task<long?> EstimateRowsAsync(string schema, string table) => Task.Run(() => session.EstimateRowsAsync(schema, table));

    public Task CheckAsync(CancellationToken cancel) => Task.Run(() => session.CheckAsync(cancel), cancel);

    /// <summary>Whether it can be answered without asking the server.</summary>
    public bool KnowsObjects(string schema) => _known.TryGetValue($"o\0{schema}", out var task) && task.IsCompletedSuccessfully;

    public void Forget()
    {
        _version++;
        _known.Clear();
        session.ForgetSearch();
    }

    private async Task<T> Once<T>(string key, Func<Task<T>> ask)
    {
        // Some drivers do part of the work before the first wait.
        var task = (Task<T>)_known.GetOrAdd(key, _ => Task.Run(ask));
        try
        {
            return await task;
        }
        catch
        {
            // The next time it is asked again.
            _known.TryRemove(new KeyValuePair<string, Task>(key, task));
            throw;
        }
    }
}
