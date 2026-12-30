using System.Collections.Concurrent;
using KinSQL.Core.Connections;

namespace KinSQL.Desktop.Connections;

/// <summary>What is known of the tables of a server. It is asked once, when it is needed.</summary>
public sealed class Catalog(SqlSession session)
{
    private readonly ConcurrentDictionary<string, Task> _known = new();

    public string DefaultSchema => session.DefaultSchema;

    public Task<IReadOnlyList<string>> SchemasAsync() => Once("", () => session.ListSchemasAsync());

    public Task<IReadOnlyList<SchemaObject>> ObjectsAsync(string schema) => Once($"o\0{schema}", () => session.ListObjectsAsync(schema));

    public Task<TableInfo> TableAsync(string schema, string table) => Once($"t\0{schema}\0{table}", () => session.DescribeAsync(schema, table));

    /// <summary>It changes all the time, so it is asked each time.</summary>
    public Task<long?> EstimateRowsAsync(string schema, string table) => Task.Run(() => session.EstimateRowsAsync(schema, table));

    public Task CheckAsync(CancellationToken cancel) => Task.Run(() => session.CheckAsync(cancel), cancel);

    /// <summary>Whether it can be answered without asking the server.</summary>
    public bool KnowsObjects(string schema) => _known.TryGetValue($"o\0{schema}", out var task) && task.IsCompletedSuccessfully;

    public void Forget() => _known.Clear();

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
