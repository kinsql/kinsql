using System.Globalization;
using KinSQL.Core.Backups;
using KinSQL.Core.Connections;

namespace KinSQL.Provider.PostgreSql;

/// <summary>Copies with pg_dump, and restores with pg_restore.</summary>
internal sealed class PostgreSqlBackups : BackupMaker
{
    public override IReadOnlyList<BackupFormat> Formats => [BackupFormat.Dump, BackupFormat.Sql];

    public override IReadOnlyList<string> Programs(bool restores) => [restores ? "pg_restore" : "pg_dump"];

    public override IReadOnlyList<string> UsualFolders => OperatingSystem.IsWindows() ? ["C:/Program Files/PostgreSQL/*/bin", "C:/Program Files/PostgreSQL/*/pgAdmin 4/runtime"]
        : OperatingSystem.IsMacOS() ? ["/opt/homebrew/bin", "/opt/homebrew/opt/libpq/bin", "/opt/homebrew/opt/postgresql@*/bin", "/usr/local/bin", "/usr/local/opt/libpq/bin", "/Applications/Postgres.app/Contents/Versions/*/bin", "/Library/PostgreSQL/*/bin"]
        : ["/usr/bin", "/usr/local/bin", "/usr/lib/postgresql/*/bin", "/usr/pgsql-*/bin"];

    /// <summary>One that is older than the server does not know all that it can have, and refuses.</summary>
    public override BackupProgram? Choose(IEnumerable<BackupProgram> programs, string serverVersion)
    {
        var number = serverVersion.Split(' ').Skip(1).FirstOrDefault()?.Split('.')[0];
        var least = int.TryParse(number, CultureInfo.InvariantCulture, out var major) ? major : 0;
        return programs.Where(program => program.Version.Major >= least).MaxBy(program => program.Version);
    }

    private static List<string> Server(ConnectionSettings settings) =>
        // With the tunnel, the name is still the one of the certificate, and the address goes apart.
        ["-h", settings.ExpectedName, "-p", settings.Port.ToString(CultureInfo.InvariantCulture), "-U", settings.User, "-w"];

    // A name with these signs would be read as other options of the connection.
    private static string Name(string database) =>
        database.Contains('=') || database.Contains("://", StringComparison.Ordinal) ? $"dbname='{database.Replace(@"\", @"\\").Replace("'", @"\'")}'" : database;

    public override IReadOnlyList<string> Arguments(BackupRequest request, ConnectionSettings settings, BackupProgram program)
    {
        var arguments = Server(settings);
        arguments.Add(request.Format == BackupFormat.Dump ? "-Fc" : "-Fp");
        if (request.Content != BackupContent.All) arguments.Add(request.Content == BackupContent.Structure ? "-s" : "-a");
        foreach (var table in request.Tables) arguments.AddRange(["-t", $"{Quote(table.Schema)}.{Quote(table.Name)}"]);
        arguments.AddRange(["-f", request.Path, "-d", Name(request.Database)]);
        return arguments;

        // Without the quotes, * and ? are any letter, and the capital letters are lost.
        static string Quote(string name) => name.All(letter => letter is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_') ? name : $"\"{name.Replace("\"", "\"\"")}\"";
    }

    private static Dictionary<string, string> Variables(ConnectionSettings settings)
    {
        var variables = new Dictionary<string, string>
        {
            ["PGPASSWORD"] = settings.Password,
            ["PGAPPNAME"] = "KinSQL",
            ["PGCONNECT_TIMEOUT"] = "15",
            ["PGSSLMODE"] = settings.Encryption switch { Encryption.Verified => "verify-full", Encryption.Authority => "verify-ca", Encryption.Required => "require", _ => "prefer" },
            // Other servers of the settings of this computer are not wanted.
            ["PGSERVICEFILE"] = "",
            ["PGPASSFILE"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null",
        };
        if (settings.ExpectedName != settings.Host) variables["PGHOSTADDR"] = settings.Host == "localhost" ? "127.0.0.1" : settings.Host;
        if (settings.AuthorityFile.Length > 0) variables["PGSSLROOTCERT"] = settings.AuthorityFile;
        else if (settings.Encryption is Encryption.Verified or Encryption.Authority)
        {
            // Who the system trusts. It always looks at the name too.
            variables["PGSSLROOTCERT"] = "system";
            variables["PGSSLMODE"] = "verify-full";
        }
        else variables["PGSSLROOTCERT"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        if (settings.CertificateFile.Length > 0) (variables["PGSSLCERT"], variables["PGSSLKEY"]) = (settings.CertificateFile, settings.KeyFile);
        return variables;
    }

    protected override async Task<string> WriteAsync(BackupRequest request, ConnectionSettings settings, BackupProgram? program, IProgress<long>? written, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (settings.BeforeOpen is { } prepare) await prepare(cancel);
        var (_, warnings) = await ToolProcess.RunAsync(program.Path, Arguments(request, settings, program), Variables(settings), ["PG"], () => written?.Report(new FileInfo(request.Path).Length), cancel);
        return warnings;
    }

    protected override async Task CheckAsync(string path, BackupFormat format, BackupProgram? checker, CancellationToken cancel)
    {
        if (format == BackupFormat.Sql)
        {
            if (!(await ReadEndAsync(path, cancel)).Contains("PostgreSQL database dump complete", StringComparison.Ordinal)) throw new BackupFailedException("The file does not have its end");
        }
        // It reads the list of what is in the file, that is at its start and is written again at the end.
        else if (checker != null) await ToolProcess.RunAsync(checker.Path, ["-l", path], new Dictionary<string, string>(), ["PG"], null, cancel);
        else if (new FileInfo(path).Length == 0) throw new BackupFailedException("The file is empty");
    }

    public override bool Restores(BackupFormat format) => format == BackupFormat.Dump;

    public override async Task<string> RestoreAsync(RestoreRequest request, ConnectionSettings settings, BackupProgram? program, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (settings.BeforeOpen is { } prepare) await prepare(cancel);
        // In one transaction, so that it is all or nothing.
        List<string> arguments = [.. Server(settings), "-d", Name(request.Database), "--single-transaction", "--exit-on-error"];
        if (request.Cleans) arguments.AddRange(["--clean", "--if-exists"]);
        if (!request.KeepsOwners) arguments.AddRange(["--no-owner", "--no-acl"]);
        arguments.Add(request.Path);
        var (_, warnings) = await ToolProcess.RunAsync(program.Path, arguments, Variables(settings), ["PG"], null, cancel);
        return warnings;
    }
}
