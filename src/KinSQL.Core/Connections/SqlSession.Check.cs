using System.Text;
using KinSQL.Core.Queries;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;

namespace KinSQL.Core.Connections;

/// <summary>The part that says how a transfer would go. It only reads, and only in sessions that the server keeps so.</summary>
public abstract partial class SqlSession
{
    private const int KeysAtOnce = 200;
    private const int LongestSearch = 256 * 1024;

    /// <summary>The server and the account of this session, to know whether two connections are the same place.</summary>
    public abstract Task<ServerPlace> ReadPlaceAsync(CancellationToken cancel = default);

    /// <summary>All that limits what can be inserted in a table.</summary>
    public abstract Task<TransferTarget> InspectTargetAsync(SchemaObject item, CancellationToken cancel = default);

    /// <summary>Runs a query and gives its rows to a check.</summary>
    internal QueryRun Check(string sql, TransferCheck check, IReadOnlyList<ParameterValue>? values)
    {
        if (settings.CanWrite) throw new InvalidOperationException("The session of the source has to be one that only reads");
        var query = ReadQuery(sql, values);
        if (Dialect.RefuseToRead(query.Masked) is { } refusal) throw new QueryRefusedException(refusal);
        CheckTransaction();
        if (_running is { Completion.IsCompleted: false }) throw new InvalidOperationException("A query is already running");
        return _running = new QueryRun((run, cancel) => FetchAsync(query, null, new CheckTarget(check), run, cancel));
    }

    /// <summary>Looks in a table for some of the keys of a list. What is equal is what the table takes as equal.</summary>
    /// <param name="first">The first one to look for.</param>
    /// <returns>The first one that was not looked for, and the keys that are in the table.</returns>
    /// <exception cref="NotSupportedException">The text of a key is not enough to find it.</exception>
    internal async Task<(long Next, List<string?[]> Found)> FindKeysAsync(SchemaObject table, IReadOnlyList<TableColumn> columns, ResultStore keys, long first, CancellationToken cancel)
    {
        var names = columns.Select(column => Dialect.Write(column.Name)).ToArray();
        var text = new StringBuilder($"SELECT {string.Join(", ", names)} FROM {Dialect.Write(table.Schema)}.{Dialect.Write(table.Name)} WHERE ");
        var next = first;
        for (; next < first + KeysAtOnce && text.Length < LongestSearch && keys.TryRead(next, out var row); next++)
        {
            var cells = row.Cells();
            if (next > first) text.Append(names.Length == 1 ? ", " : " OR ");
            else if (names.Length == 1) text.Append(names[0]).Append(" IN (");
            for (var i = 0; i < names.Length; i++)
            {
                cells.Next();
                var value = Dialect.KeyLiteral(cells.Text(), cells.IsBinary, columns[i].Type, columns[i].Type, false) ?? throw new NotSupportedException($"{columns[i].Name} {columns[i].Type}");
                if (names.Length == 1) text.Append(value);
                else text.Append(i == 0 ? "(" : " AND ").Append(names[i]).Append(" = ").Append(value);
            }
            if (names.Length > 1) text.Append(')');
        }
        if (names.Length == 1) text.Append(')');
        return (next, await ListAsync(text.ToString(), [], cancel));
    }

    private sealed class CheckTarget(TransferCheck check) : IRowTarget
    {
        public void Start(IReadOnlyList<ResultColumn> columns, QueryRun run) => check.Start(columns);
        public void Add(RowWriter row) => check.Add(row.Row);
    }
}
