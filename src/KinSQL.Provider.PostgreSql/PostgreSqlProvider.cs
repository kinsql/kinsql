using KinSQL.Core.Backups;
using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using KinSQL.Core.Structure;

namespace KinSQL.Provider.PostgreSql;

public sealed class PostgreSqlProvider : DatabaseProvider
{
    public override string Id => "postgresql";
    public override string Name => "PostgreSQL";
    public override int DefaultPort => 5432;
    public override SqlDialect Dialect => PostgreSqlDialect.Instance;
    public override TableWriter Tables { get; } = new PostgreSqlTableWriter();
    public override BackupMaker Backups { get; } = new PostgreSqlBackups();

    public override Task<SqlSession> OpenAsync(ConnectionSettings settings, CancellationToken cancel = default) =>
        PostgreSqlSession.OpenAsync(settings, cancel);

    public override ServerError? Explain(Exception error) => PostgreSqlSession.Read(error);
}
