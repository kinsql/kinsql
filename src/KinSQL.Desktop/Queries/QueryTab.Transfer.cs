using System.Diagnostics;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Transfer;

namespace KinSQL.Desktop.Queries;

/// <summary>The part that moves data between the server and a file. The window can be used in the meantime.</summary>
public sealed partial class QueryTab
{
    // What is shown while a file is written or read.
    private Func<string>? _progress;

    /// <summary>Runs the query again and writes all its rows to a file, without showing them.</summary>
    /// <param name="values">The ones of its parameters when it ran, or null if it has none. They are not asked again: the rows are of these ones.</param>
    public Task ExportAsync(string sql, ExportChoice choice, IReadOnlyList<ParameterValue>? values = null) => BusyAsync(async () =>
    {
        if (await ReadyAsync() is not { } ready) return;
        var (session, connection) = ready;
        var mayChange = !session.GuardsReads;
        if (!await MayReadAsync(session, connection, sql, values)) return;
        var started = DateTimeOffset.Now;
        var file = choice.Open(session.Dialect);
        QueryRun run;
        try
        {
            run = _run = session.Export(sql, file, mayChange, values);
        }
        catch
        {
            file.Dispose();
            throw;
        }
        _progress = () => T.Exporting(file.Rows, file.Bytes, run.Elapsed);
        var outcome = await run.Completion;
        _progress = null;
        Status = outcome == QueryOutcome.Complete ? T.Exported(file.Rows, file.Bytes, run.Elapsed, choice.Path)
            : outcome == QueryOutcome.Canceled ? T.ExportCanceled : T.ExportFailed(ParameterTexts.Hide(Errors.Describe(run.Error!), values));
        _host.Ran(new(connection.Profile.Id, connection.Name, Schema, sql, started, run.Elapsed, file.Rows, outcome.ToString()), session.Dialect.Syntax);
    });

    /// <summary>Writes the rows that are already here. The server is not asked for anything.</summary>
    public Task ExportLoadedAsync(ResultStore rows, ExportChoice choice) => BusyAsync(async () =>
    {
        var (clock, stop) = (Stopwatch.StartNew(), _waiting!.Token);
        using var file = choice.Open(Document.Dialect);
        _progress = () => T.Exporting(file.Rows, file.Bytes, clock.Elapsed);
        try
        {
            await Task.Run(() =>
            {
                file.Start(rows.Columns);
                var count = rows.RowCount;
                for (var i = 0L; i < count; i++)
                {
                    stop.ThrowIfCancellationRequested();
                    if (!rows.TryRead(i, out var row)) throw new InvalidOperationException("The result was closed");
                    file.Add(row);
                }
                file.Finish();
            }, stop);
            Status = T.Exported(file.Rows, file.Bytes, clock.Elapsed, choice.Path);
        }
        catch (OperationCanceledException)
        {
            Status = T.ExportCanceled;
        }
        catch (Exception error)
        {
            Status = T.ExportFailed(Errors.Describe(error));
        }
    });

    private async Task<(SqlSession Session, Connection Connection)?> ReadyAsync()
    {
        if (Connection is not { } connection)
        {
            Status = T.ChooseConnection;
            return null;
        }
        if (!connection.IsConnected && !await _host.ConnectAsync(connection)) return null;
        return (await SessionAsync(connection), connection);
    }

    /// <summary>Reads a file of SQL to say what it has, asks, and runs it.</summary>
    public Task RunFileAsync(string path) => BusyAsync(async () =>
    {
        if (await ReadyAsync() is not { } ready) return;
        var (session, connection) = ready;
        var (dialect, cancel) = (session.Dialect, _waiting!.Token);
        // It is the same file in both readings: nobody can change it in the middle.
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var length = Math.Max(1, file.Length);
        _progress = () => T.ReadingFile(100 * PositionOf(file) / length);
        var summary = await Task.Run(() => ScriptSummary.Read(Open(), dialect, cancel), cancel);
        if (summary.Statements == 0)
        {
            Status = T.FileIsEmpty;
            return;
        }
        if (_host.UsesParameters && summary.Parameter.Line > 0)
        {
            Status = T.FileHasParameters(summary.Parameter.Name, summary.Parameter.Line);
            return;
        }
        var isProduction = connection.Profile.Environment == DatabaseEnvironment.Production;
        var question = T.RunFileQuestion(Path.GetFileName(path), connection.Name, Schema, isProduction, summary);
        if (await _host.Dialogs.AskPolicyAsync(question, summary.Committing == 0, isProduction || summary.Broad > 0) is not { } policy) return;
        file.Position = 0;
        await ImportAsync(session, connection, T.RunFileNote(path), file, length, isRows: false, (progress, stop) => session.ImportAsync(Open(), policy, progress, stop), () => "");

        ScriptReader Open() => new(CsvReader.Open(file, isLatin: false), dialect.Syntax, dialect.HasClientCommands);
    });

    /// <summary>Inserts the rows of a CSV in a table.</summary>
    public Task ImportCsvAsync(string path, string schema, string table) => BusyAsync(async () =>
    {
        if (await ReadyAsync() is not { } ready) return;
        var (session, connection) = ready;
        var info = await session.DescribeAsync(schema, table, _waiting!.Token);
        var isProduction = connection.Profile.Environment == DatabaseEnvironment.Production;
        var name = $"{session.Dialect.Write(schema)}.{session.Dialect.Write(table)}";
        if (await _host.Dialogs.AskCsvAsync(new(path, schema, table, name, info, session.Dialect, connection.Name, isProduction)) is not { } choice) return;
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var rejected = new RejectedRows(path, choice.Separator);
        var inserter = new RowInserter(session.Dialect, schema, table, choice.Columns, info.CanUndo, choice.EmptyIsNull, choice.Style);
        await ImportAsync(session, connection, T.ImportNote(path, name), file, Math.Max(1, file.Length), isRows: true,
            (progress, stop) => session.InsertAsync(inserter, Read(progress), choice.Policy, progress, rejected.Add, stop), () => rejected.Path);

        IEnumerable<(long, IReadOnlyList<string?>)> Read(ImportProgress progress)
        {
            var reader = new CsvReader(CsvReader.Open(file, choice.IsLatin), choice.Separator);
            var values = new List<string?>();
            if (choice.HasHeader) reader.Read(values);
            while (reader.Read(values))
            {
                if (choice.SkipsWrong && CsvReport.Check(values, choice.Columns, choice.Style ?? new(), choice.EmptyIsNull) is not CsvProblem.None and var problem)
                {
                    progress.Rejected++;
                    rejected.Add(reader.Line, values, T.Problem(problem));
                }
                else yield return (reader.Line, [.. values]);
            }
        }
    });

    private async Task ImportAsync(SqlSession session, Connection connection, string note, FileStream file, long length, bool isRows,
        Func<ImportProgress, CancellationToken, Task<ImportResult>> import, Func<string> rejectedPath)
    {
        var (started, clock, progress) = (DateTimeOffset.Now, Stopwatch.StartNew(), new ImportProgress());
        _progress = () => T.Importing(isRows, progress.Done, progress.Rejected, 100 * PositionOf(file) / length, clock.Elapsed);
        var result = await import(progress, _waiting!.Token);
        _progress = null;
        connection.Catalog?.Forget();
        Status = T.Imported(isRows, result, progress.Rejected, rejectedPath(), clock.Elapsed, result.Error == null ? "" : Errors.Describe(result.Error));
        _host.Ran(new(connection.Profile.Id, connection.Name, Schema, note, started, clock.Elapsed, result.Saved, result.Outcome.ToString()), session.Dialect.Syntax);
    }

    private static long PositionOf(FileStream file)
    {
        try
        {
            return file.Position;
        }
        catch (ObjectDisposedException)
        {
            return 0;
        }
    }
}
