using KinSQL.Core.Backups;
using KinSQL.Core.Connections;
using Microsoft.Data.Sqlite;
using static SQLitePCL.raw;

namespace KinSQL.Provider.Sqlite;

/// <summary>Copies the file with what SQLite has for it, that works also while others use it.</summary>
internal sealed class SqliteBackups : BackupMaker
{
    private const int PagesPerStep = 2000;

    public override IReadOnlyList<BackupFormat> Formats => [BackupFormat.File];
    public override bool HasParts => false;
    public override bool Restores(BackupFormat format) => format == BackupFormat.File;

    protected override Task<string> WriteAsync(BackupRequest request, ConnectionSettings settings, BackupProgram? program, IProgress<long>? written, CancellationToken cancel) =>
        CopyAsync(settings.Database, request.Path, written, cancel);

    /// <summary>The database is changed in one transaction, also for the ones that have it open.</summary>
    public override async Task<string> RestoreAsync(RestoreRequest request, ConnectionSettings settings, BackupProgram? program, CancellationToken cancel)
    {
        if (!File.Exists(settings.Database)) throw new FileNotFoundException($"There is no file {settings.Database}");
        if (Path.GetFullPath(request.Path).Equals(Path.GetFullPath(settings.Database), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) throw new BackupFailedException("The file is the same database");
        await CheckAsync(request.Path, BackupFormat.File, null, cancel);
        return await CopyAsync(request.Path, settings.Database, null, cancel);
    }

    private static SqliteConnection Open(string path, bool canWrite)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(path), Mode = canWrite ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly, Pooling = false }.ConnectionString);
        connection.Open();
        return connection;
    }

    private static Task<string> CopyAsync(string from, string to, IProgress<long>? written, CancellationToken cancel) => Task.Run(() =>
    {
        using var source = Open(from, false);
        using var target = Open(to, true);
        // It is asked before, so that a file that is not a database is not copied over one that is.
        using var command = source.CreateCommand();
        command.CommandText = "PRAGMA page_size";
        var size = (long)command.ExecuteScalar()!;
        var copy = sqlite3_backup_init(target.Handle!, "main", source.Handle!, "main");
        if (copy.IsInvalid) throw new BackupFailedException(sqlite3_errmsg(target.Handle!).utf8_to_string());
        try
        {
            var waits = 0;
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                var result = sqlite3_backup_step(copy, PagesPerStep);
                if (result == SQLITE_DONE) break;
                if (result is SQLITE_BUSY or SQLITE_LOCKED)
                {
                    // Someone is writing. It is waited for, but not for ever.
                    if (++waits > 100) throw new BackupFailedException(sqlite3_errstr(result).utf8_to_string());
                    Thread.Sleep(100);
                    continue;
                }
                if (result != SQLITE_OK) throw new BackupFailedException(sqlite3_errstr(result).utf8_to_string());
                waits = 0;
                written?.Report((sqlite3_backup_pagecount(copy) - sqlite3_backup_remaining(copy)) * size);
            }
        }
        finally
        {
            // If it did not end, this undoes what was written.
            sqlite3_backup_finish(copy);
        }
        return "";
    }, cancel);

    protected override Task CheckAsync(string path, BackupFormat format, BackupProgram? checker, CancellationToken cancel) => Task.Run(() =>
    {
        try
        {
            using var connection = Open(path, false);
            using var stopping = cancel.Register(() => sqlite3_interrupt(connection.Handle!));
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA quick_check(1)";
            var result = command.ExecuteScalar() as string;
            if (result != "ok") throw new BackupFailedException(result ?? "The file is not complete");
        }
        catch (SqliteException error) when (!cancel.IsCancellationRequested)
        {
            throw new BackupFailedException(error.Message, error);
        }
    }, cancel);
}
