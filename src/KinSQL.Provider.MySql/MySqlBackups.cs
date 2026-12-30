using System.Globalization;
using KinSQL.Core.Backups;
using KinSQL.Core.Connections;

namespace KinSQL.Provider.MySql;

/// <summary>Copies with mysqldump or mariadb-dump. What they write is SQL, and it runs like any other file.</summary>
internal sealed class MySqlBackups : BackupMaker
{
    public override IReadOnlyList<BackupFormat> Formats => [BackupFormat.Sql];
    public override bool HasRoutines => true;

    public override IReadOnlyList<string> Programs(bool restores) => restores ? [] : ["mariadb-dump", "mysqldump"];

    public override IReadOnlyList<string> UsualFolders => OperatingSystem.IsWindows()
        ? ["C:/Program Files/MySQL/*/bin", "C:/Program Files/MySQL/MySQL Workbench*", "C:/Program Files/MariaDB*/bin", "C:/xampp/mysql/bin", "C:/laragon/bin/mysql/*/bin", "C:/wamp64/bin/mysql/*/bin", "C:/wamp64/bin/mariadb/*/bin"]
        : OperatingSystem.IsMacOS() ? ["/opt/homebrew/bin", "/opt/homebrew/opt/mysql-client/bin", "/opt/homebrew/opt/mariadb/bin", "/usr/local/bin", "/usr/local/mysql/bin", "/Applications/MySQLWorkbench.app/Contents/MacOS"]
        : ["/usr/bin", "/usr/local/bin", "/usr/local/mysql/bin"];

    /// <summary>Each family knows better its own server.</summary>
    public override BackupProgram? Choose(IEnumerable<BackupProgram> programs, string serverVersion) =>
        programs.OrderByDescending(program => program.IsMaria == serverVersion.StartsWith("MariaDB", StringComparison.Ordinal)).ThenByDescending(program => program.Version).FirstOrDefault();

    public override IReadOnlyList<string> Arguments(BackupRequest request, ConnectionSettings settings, BackupProgram program)
    {
        // The settings of this computer could change the server, or what is copied. This has to be the first one.
        List<string> arguments = ["--no-defaults", "-h", settings.Host, "-P", settings.Port.ToString(CultureInfo.InvariantCulture), "--protocol=TCP", "-u", settings.User];
        arguments.AddRange(Encryption(settings, program));
        // All the tables are seen as they were in the same moment, and nobody waits.
        arguments.AddRange(["--single-transaction", "--quick", "--hex-blob", "--no-tablespaces", "--default-character-set=utf8mb4"]);
        // The ones of MySQL 8 ask for things that the others do not have.
        if (!program.IsMaria && program.Version.Major >= 8) arguments.Add("--column-statistics=0");
        if (!program.IsMaria && program.Version >= new Version(5, 6)) arguments.Add("--set-gtid-purged=OFF");
        if (request.Content == BackupContent.Structure) arguments.Add("--no-data");
        if (request.Content == BackupContent.Data) arguments.AddRange(["--no-create-info", "--skip-triggers"]);
        else if (request.HasRoutines && request.Tables.Count == 0) arguments.AddRange(["--routines", "--events"]);
        arguments.AddRange([$"--result-file={request.Path}", request.Database, .. request.Tables.Select(table => table.Name)]);
        return arguments;
    }

    private static List<string> Encryption(ConnectionSettings settings, BackupProgram program)
    {
        var arguments = new List<string>();
        if (program.IsMaria)
        {
            if (settings.Encryption != Core.Connections.Encryption.Preferred) arguments.Add("--ssl");
            arguments.Add(settings.Encryption is Core.Connections.Encryption.Verified or Core.Connections.Encryption.Authority ? "--ssl-verify-server-cert" : "--skip-ssl-verify-server-cert");
        }
        else
        {
            arguments.Add("--ssl-mode=" + settings.Encryption switch
            {
                // In a tunnel, the name of the server is not the one that is called.
                Core.Connections.Encryption.Verified when settings.ExpectedName == settings.Host => "VERIFY_IDENTITY",
                Core.Connections.Encryption.Verified or Core.Connections.Encryption.Authority => "VERIFY_CA",
                Core.Connections.Encryption.Required => "REQUIRED",
                _ => "PREFERRED",
            });
        }
        if (settings.AuthorityFile.Length > 0) arguments.Add($"--ssl-ca={settings.AuthorityFile}");
        if (settings.CertificateFile.Length > 0) arguments.AddRange([$"--ssl-cert={settings.CertificateFile}", $"--ssl-key={settings.KeyFile}"]);
        return arguments;
    }

    protected override async Task<string> WriteAsync(BackupRequest request, ConnectionSettings settings, BackupProgram? program, IProgress<long>? written, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (settings.BeforeOpen is { } prepare) await prepare(cancel);
        var (_, warnings) = await ToolProcess.RunAsync(program.Path, Arguments(request, settings, program), new Dictionary<string, string> { ["MYSQL_PWD"] = settings.Password }, ["MYSQL", "MARIADB"],
            () => written?.Report(new FileInfo(request.Path).Length), cancel);
        return warnings;
    }

    protected override async Task CheckAsync(string path, BackupFormat format, BackupProgram? checker, CancellationToken cancel)
    {
        if (!(await ReadEndAsync(path, cancel)).Contains("-- Dump completed", StringComparison.Ordinal)) throw new BackupFailedException("The file does not have its end");
    }

    public override bool Restores(BackupFormat format) => false;
}
