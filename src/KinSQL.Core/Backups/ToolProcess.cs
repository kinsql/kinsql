using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace KinSQL.Core.Backups;

/// <summary>Finds and runs the programs of the engines.</summary>
public static partial class ToolProcess
{
    // An error says what matters at its end, and a program could write without stopping.
    private const int MostText = 20_000;

    /// <param name="variables">Where the password goes. The arguments can be seen by all the users of the computer.</param>
    /// <param name="prefixes">The variables of the engine that this computer already has are taken away, because they change what the program does.</param>
    /// <param name="tick">Called now and then while it runs.</param>
    /// <returns>What it wrote in its output and in its errors.</returns>
    /// <exception cref="BackupFailedException">It could not start, or it said that it failed.</exception>
    public static async Task<(string Output, string Errors)> RunAsync(string program, IEnumerable<string> arguments, IReadOnlyDictionary<string, string> variables, IReadOnlyList<string> prefixes, Action? tick, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(program) ?? "",
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        foreach (var name in start.Environment.Keys.Where(name => prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))).ToList()) start.Environment.Remove(name);
        // The messages of the programs are not always in the letters that they say, except in English.
        start.Environment["LC_MESSAGES"] = "C";
        foreach (var (name, value) in variables) start.Environment[name] = value;
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            throw new BackupFailedException(error.Message, error);
        }
        // Nobody can answer if it asks something.
        process.StandardInput.Close();
        var (output, errors) = (ReadAsync(process.StandardOutput), ReadAsync(process.StandardError));
        try
        {
            var end = process.WaitForExitAsync(cancel);
            while (await Task.WhenAny(end, Task.Delay(300, CancellationToken.None)) != end) tick?.Invoke();
            await end;
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception error) when (error is InvalidOperationException or Win32Exception)
            {
                // It ended by itself in the meantime.
            }
            // Its file cannot be deleted until it is closed.
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        var (said, problems) = (await output, (await errors).Trim());
        if (process.ExitCode != 0) throw new BackupFailedException(problems.Length > 0 ? problems : $"{Path.GetFileNameWithoutExtension(program)}: {process.ExitCode}");
        return (said, problems);
    }

    private static async Task<string> ReadAsync(StreamReader reader)
    {
        var text = new StringBuilder();
        var part = new char[4096];
        while (await reader.ReadAsync(part) is > 0 and var count)
        {
            text.Append(part, 0, count);
            if (text.Length > MostText * 2) text.Remove(0, text.Length - MostText);
        }
        return text.ToString();
    }

    /// <summary>Looks for programs where they usually are, and asks each one which version it is.</summary>
    /// <param name="first">A folder that the user chose, or empty.</param>
    public static async Task<IReadOnlyList<BackupProgram>> FindAsync(IReadOnlyList<string> names, string first, IReadOnlyList<string> usual, CancellationToken cancel = default)
    {
        // A folder that is not complete would depend on where KinSQL was opened.
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(folder => folder.Trim('"')).Where(Path.IsPathFullyQualified);
        var folders = new[] { first }.Where(Path.IsPathFullyQualified).Concat(path).Concat(usual.SelectMany(Expand)).Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var found = new List<BackupProgram>();
        foreach (var file in folders.SelectMany(folder => names.Select(name => Path.Combine(folder, OperatingSystem.IsWindows() ? name + ".exe" : name))).Where(File.Exists))
        {
            if (await AskAsync(file, cancel) is { } program) found.Add(program);
        }
        return found;
    }

    private static async Task<BackupProgram?> AskAsync(string file, CancellationToken cancel)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            var (text, _) = await RunAsync(file, ["--version"], new Dictionary<string, string>(), [], null, limit.Token);
            return Read(file, text);
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
            // It is not what its name says, or it does not work here.
            return null;
        }
    }

    // pg_dump (PostgreSQL) 18.1 · mysqldump  Ver 8.0.36 for Win64 · mysqldump  Ver 10.13 Distrib 5.7.44, for Linux · mariadb-dump from 11.8.10-MariaDB, client 10.20
    [GeneratedRegex(@"(?:\(PostgreSQL\)|\bDistrib|\bfrom|\bVer)\s+(?<number>\d+(\.\d+){0,2})(?<maria>-MariaDB)?")]
    private static partial Regex VersionText();

    internal static BackupProgram? Read(string file, string text)
    {
        // With "Ver" and "Distrib", the second one is the one of the server that it came with.
        if (VersionText().Matches(text).OrderByDescending(match => !match.Value.StartsWith("Ver", StringComparison.Ordinal)).FirstOrDefault() is not { } match) return null;
        var number = match.Groups["number"].Value;
        return new(file, Path.GetFileNameWithoutExtension(file), Version.Parse(number.Contains('.') ? number : number + ".0"), match.Groups["maria"].Success);
    }

    /// <summary>A * is any folder.</summary>
    private static IEnumerable<string> Expand(string folder)
    {
        IEnumerable<string> found = [""];
        foreach (var part in folder.Split('/'))
        {
            found = found.SelectMany(start => !part.Contains('*') ? [start.Length == 0 ? part + (part.EndsWith(':') || part.Length == 0 ? "/" : "") : Path.Combine(start, part)] : List(start, part)).ToList();
        }
        return found.Where(Directory.Exists);

        static IEnumerable<string> List(string start, string pattern)
        {
            try
            {
                return Directory.Exists(start) ? Directory.GetDirectories(start, pattern) : [];
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
    }
}
