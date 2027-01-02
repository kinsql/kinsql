using KinSQL.Core.Connections;

namespace KinSQL.Provider.Sqlite;

internal sealed partial class SqliteSession
{
    public override IReadOnlyList<StoredKind> StoredKinds => [StoredKind.Trigger];

    protected override async Task<IReadOnlyList<StoredObject>> ReadStoredAsync(string schema, StoredKind kind, CancellationToken cancel)
    {
        var rows = await ListAsync($"SELECT name, tbl_name FROM {List(schema)} WHERE type = 'trigger' ORDER BY name COLLATE NOCASE", [], cancel);
        return rows.ConvertAll(row => new StoredObject(schema, row[0]!, kind, Table: row[1]!));
    }

    protected override async Task<StoredDetails?> ReadStoredAsync(StoredObject item, CancellationToken cancel)
    {
        if (item.Kind != StoredKind.Trigger) throw new NotSupportedException($"{ServerVersion} has no {item.Kind}");
        var rows = await ListAsync($"""
            SELECT t.sql, t.tbl_name, EXISTS (SELECT 1 FROM {List(item.Schema)} v WHERE v.type = 'view' AND v.name = t.tbl_name COLLATE NOCASE)
            FROM {List(item.Schema)} t WHERE t.type = 'trigger' AND t.name = @p0
            """, [item.Name], cancel);
        return rows is not [var row] ? null : new(row[0], []) { Table = new(item.Schema, row[1]!, row[2] == "1" ? ObjectKind.View : ObjectKind.Table) };
    }
}
