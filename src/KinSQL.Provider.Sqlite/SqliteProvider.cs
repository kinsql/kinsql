using KinSQL.Core.Backups;
using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using KinSQL.Core.Structure;

namespace KinSQL.Provider.Sqlite;

public sealed class SqliteProvider : DatabaseProvider
{
    public override string Id => "sqlite";
    public override string Name => "SQLite";
    public override int DefaultPort => 0;
    public override SqlDialect Dialect => SqliteDialect.Instance;
    public override TableWriter Tables { get; } = new SqliteTableWriter();
    public override BackupMaker Backups { get; } = new SqliteBackups();

    public override Task<SqlSession> OpenAsync(ConnectionSettings settings, CancellationToken cancel = default) =>
        SqliteSession.OpenAsync(settings, cancel);

    public override ServerError? Explain(Exception error) => SqliteSession.Read(error);
}
