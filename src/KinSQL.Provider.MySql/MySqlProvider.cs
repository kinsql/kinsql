using KinSQL.Core.Backups;
using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using KinSQL.Core.Structure;

namespace KinSQL.Provider.MySql;

public sealed class MySqlProvider : DatabaseProvider
{
    public override string Id => "mysql";
    public override string Name => "MySQL / MariaDB";
    public override int DefaultPort => 3306;
    public override SqlDialect Dialect => MySqlDialect.Instance;
    public override TableWriter Tables { get; } = new MySqlTableWriter();
    public override BackupMaker Backups { get; } = new MySqlBackups();

    public override Task<SqlSession> OpenAsync(ConnectionSettings settings, CancellationToken cancel = default) =>
        MySqlSession.OpenAsync(settings, cancel);

    public override ServerError? Explain(Exception error) => MySqlSession.Read(error);
}
