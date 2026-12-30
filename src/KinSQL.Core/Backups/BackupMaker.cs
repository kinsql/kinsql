using KinSQL.Core.Connections;

namespace KinSQL.Core.Backups;

public enum BackupContent { All, Structure, Data }

public enum BackupFormat
{
    /// <summary>The compressed one of pg_dump.</summary>
    Dump,
    Sql,
    /// <summary>Another database, in the engines where it is a file.</summary>
    File,
}

/// <param name="Database">What is copied.</param>
/// <param name="Tables">Empty for all of them.</param>
public sealed record BackupRequest(string Path, BackupContent Content, BackupFormat Format, string Database, IReadOnlyList<SchemaObject> Tables)
{
    /// <summary>Also the functions, the procedures and the events, in the engines where they are apart.</summary>
    public bool HasRoutines { get; init; } = true;
}

/// <param name="Cleans">Deletes first what is in the file and also in the database.</param>
/// <param name="KeepsOwners">The roles of the file have to exist.</param>
public sealed record RestoreRequest(string Path, string Database, bool Cleans, bool KeepsOwners);

/// <summary>A program of the engine that is in this computer.</summary>
/// <param name="Name">Without the folder nor the extension.</param>
public sealed record BackupProgram(string Path, string Name, Version Version, bool IsMaria = false)
{
    public override string ToString() => $"{Name} {Version}";
}

/// <summary>The copy was not made, or it is not complete.</summary>
/// <param name="message">What the program said.</param>
public sealed class BackupFailedException(string message, Exception? cause = null) : Exception(message, cause);

/// <summary>Makes copies of a database and restores them.</summary>
public abstract class BackupMaker
{
    public abstract IReadOnlyList<BackupFormat> Formats { get; }

    /// <summary>It can copy only some tables, or only how they are.</summary>
    public virtual bool HasParts => true;
    public virtual bool HasRoutines => false;

    /// <summary>What can make the copy, or restore it. It is empty if no program is needed.</summary>
    public virtual IReadOnlyList<string> Programs(bool restores) => [];

    /// <summary>Where the installers of the engine leave them.</summary>
    public virtual IReadOnlyList<string> UsualFolders => [];

    /// <summary>The best one for a server, or null if none can be used with it.</summary>
    public virtual BackupProgram? Choose(IEnumerable<BackupProgram> programs, string serverVersion) => programs.MaxBy(program => program.Version);

    /// <summary>What the program is asked, without the password.</summary>
    public virtual IReadOnlyList<string> Arguments(BackupRequest request, ConnectionSettings settings, BackupProgram program) => [];

    /// <summary>It restores this file. The ones of SQL run like any other.</summary>
    public abstract bool Restores(BackupFormat format);

    /// <summary>Writes the copy next to its place, checks it and then puts it there.</summary>
    /// <param name="checker">What reads the format, to know that the file is complete.</param>
    /// <param name="written">How many bytes there are.</param>
    /// <returns>What the program warned about.</returns>
    /// <exception cref="BackupFailedException">What there was in its place is still there.</exception>
    public async Task<string> CreateAsync(BackupRequest request, ConnectionSettings settings, BackupProgram? program, BackupProgram? checker, IProgress<long>? written, CancellationToken cancel)
    {
        var partial = request.Path + ".partial";
        try
        {
            // Nobody else should read it, and the programs keep the permissions that it already has.
            var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await new FileStream(partial, options).DisposeAsync();
            var warnings = await WriteAsync(request with { Path = partial }, settings, program, written, cancel);
            await CheckAsync(partial, request.Format, checker, cancel);
            File.Move(partial, request.Path, true);
            return warnings;
        }
        catch
        {
            try
            {
                File.Delete(partial);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The first problem is the one that matters.
            }
            throw;
        }
    }

    protected abstract Task<string> WriteAsync(BackupRequest request, ConnectionSettings settings, BackupProgram? program, IProgress<long>? written, CancellationToken cancel);

    /// <exception cref="BackupFailedException">It is not complete.</exception>
    protected abstract Task CheckAsync(string path, BackupFormat format, BackupProgram? checker, CancellationToken cancel);

    /// <returns>What the program warned about.</returns>
    /// <exception cref="BackupFailedException">Nothing was changed.</exception>
    public virtual Task<string> RestoreAsync(RestoreRequest request, ConnectionSettings settings, BackupProgram? program, CancellationToken cancel) => throw new NotSupportedException();

    /// <summary>The end of a file of SQL, where the programs say that they finished.</summary>
    protected static async Task<string> ReadEndAsync(string path, CancellationToken cancel)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        file.Position = Math.Max(0, file.Length - 1024);
        using var reader = new StreamReader(file);
        return await reader.ReadToEndAsync(cancel);
    }
}
