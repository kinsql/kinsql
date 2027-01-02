using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;

namespace KinSQL.Provider.Sqlite;

internal sealed partial class SqliteSession
{
    public override Task<ServerPlace> ReadPlaceAsync(CancellationToken cancel = default)
    {
        // The same file can have another name, and in Windows its letters do not matter.
        var path = File.ResolveLinkTarget(_path, returnFinalTarget: true)?.FullName ?? _path;
        return Task.FromResult(new ServerPlace(OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path, "", ""));
    }

    public override async Task<TransferTarget> InspectTargetAsync(SchemaObject item, CancellationToken cancel = default)
    {
        var place = await ReadPlaceAsync(cancel);
        var (table, details) = (await DescribeAsync(item.Schema, item.Name, cancel), await InspectAsync(item, cancel));
        var kind = await ListAsync("SELECT type, strict FROM pragma_table_list WHERE schema = @p0 AND name = @p1 COLLATE NOCASE", [item.Schema, item.Name], cancel);
        var loose = await ListAsync("""
            SELECT DISTINCT i.name FROM pragma_index_list(@p0, @p1) l JOIN pragma_index_xinfo(l.name, @p1) i
            WHERE l."unique" AND i.key AND i.name IS NOT NULL AND i.coll <> 'BINARY'
            """, [item.Name, item.Schema], cancel);
        var triggers = await ListAsync($"SELECT name, sql FROM {List(item.Schema)} WHERE type = 'trigger' AND tbl_name = @p0 COLLATE NOCASE ORDER BY name COLLATE NOCASE", [item.Name], cancel);
        var isStrict = kind is [[_, "1"]];
        return new(item, place, table, details, table.Columns.Select(column => isStrict ? SqliteDialect.StrictTypeOf(column.Type) : Dialect.TypeOf(column.Type)).ToList())
        {
            Problem = kind is not [[{ } type, _]] ? TargetProblem.NotATable : type == "view" ? TargetProblem.View : type != "table" ? TargetProblem.NotATable
                : new FileInfo(_path).IsReadOnly ? TargetProblem.ReadOnlyServer : TargetProblem.None,
            Triggers = [.. triggers.Where(row => RunsOnInsert(row[1]!)).Select(row => $"{row[0]} (INSERT)")],
            LooseColumns = loose.Select(row => row[0]!).ToHashSet(),
            NullGetsNumber = true,
        };
    }

    /// <summary>The first of these words that is not between quotes is its event.</summary>
    private bool RunsOnInsert(string sql)
    {
        var scanner = new SqlScanner(sql, Dialect.Syntax);
        while (scanner.Next())
        {
            if (scanner.Kind != TokenKind.Word) continue;
            if (scanner.Text.Equals("insert", StringComparison.OrdinalIgnoreCase)) return true;
            if (scanner.Text.Equals("update", StringComparison.OrdinalIgnoreCase) || scanner.Text.Equals("delete", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return false;
    }
}
