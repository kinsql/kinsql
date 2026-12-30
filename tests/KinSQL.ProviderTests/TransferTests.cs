using System.Text;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Transfer;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>Data that goes to a file and comes back.</summary>
public abstract partial class ProviderTests
{
    private readonly string _files = Directory.CreateTempSubdirectory("kinsql-test-").FullName;

    protected void DeleteFiles() => Directory.Delete(_files, true);

    private string File(string name, string? text = null)
    {
        var path = Path.Combine(_files, name);
        if (text != null) System.IO.File.WriteAllText(path, text);
        return path;
    }

    private async Task<ImportResult> RunScript(string text, ImportPolicy policy, ImportProgress? progress = null)
    {
        await using var session = await OpenToWrite();
        return await session.ImportAsync(new ScriptReader(new StringReader(text), session.Dialect.Syntax, Provider.Id == "postgresql"), policy, progress ?? new(), Timeout);
    }

    private async Task<(ImportResult Result, List<(long Line, string Reason)> Rejected)> InsertCsv(string csv, string table, ImportPolicy policy)
    {
        await using var session = await OpenToWrite();
        var info = await session.DescribeAsync(Schema, table, Timeout);
        using var text = new StringReader(csv);
        var reader = new CsvReader(text, ',');
        var header = new List<string?>();
        reader.Read(header);
        var columns = header.ConvertAll(name => info.Columns.FirstOrDefault(column => column.Name == name));
        var rejected = new List<(long, string)>();
        var result = await session.InsertAsync(new RowInserter(session.Dialect, Schema, table, columns, info.CanUndo), Rows(reader), policy, new(), (line, _, reason) => rejected.Add((line, reason)), Timeout);
        return (result, rejected);

        static IEnumerable<(long, IReadOnlyList<string?>)> Rows(CsvReader reader)
        {
            var values = new List<string?>();
            while (reader.Read(values)) yield return (reader.Line, [.. values]);
        }
    }

    private async Task Export(string sql, RowFile file, QueryOutcome expected = QueryOutcome.Complete)
    {
        await using var session = await Open();
        await Ends(session.Export(sql, file), expected);
    }

    private async Task<string> Content(string table)
    {
        await using var session = await Open();
        var (_, rows, run) = await Run(session, $"SELECT * FROM {table} ORDER BY k");
        Assert.Null(run.Error);
        return string.Join('\n', rows.Select(row => string.Join('|', row.Select(value => value ?? "<null>"))));
    }

    [Fact]
    public async Task CopiesATableThroughAFileWithoutChangingIt()
    {
        var columns = string.Join(", ", Editable.Select((type, i) => $"c{i} {type.Type}"));
        foreach (var table in (string[])["one", "two"]) await Admin($"CREATE TABLE {table} (k INT PRIMARY KEY, {columns})");
        await using (var session = await OpenToWrite())
        {
            var info = await session.DescribeAsync(Schema, "one", Timeout);
            var inserter = new RowInserter(session.Dialect, Schema, "one", [.. info.Columns], info.CanUndo);
            string?[] full = ["1", .. Editable.Select(type => type.Value)], empty = ["2", .. Editable.Select(_ => (string?)null)];
            await session.InsertAsync(inserter, [(1L, full), (2L, empty)], ImportPolicy.AllOrNothing, new(), (_, _, _) => { }, Timeout);
        }
        var expected = await Content("one");
        Assert.Contains("<null>", expected);

        await Export("SELECT * FROM one", new CsvFile(File("one.csv")));
        var (inserted, _) = await InsertCsv(await System.IO.File.ReadAllTextAsync(File("one.csv"), Timeout), "two", ImportPolicy.AllOrNothing);
        Assert.True(inserted is { Outcome: ImportOutcome.Complete, Saved: 2 }, inserted.ToString());
        Assert.Equal(expected, await Content("two"));

        await Admin("DELETE FROM two");
        await Export("SELECT * FROM one", new SqlFile(File("one.sql"), Provider.Dialect, "two"));
        var ran = await RunScript(await System.IO.File.ReadAllTextAsync(File("one.sql"), Timeout), ImportPolicy.AllOrNothing);
        Assert.True(ran is { Outcome: ImportOutcome.Complete, Saved: 1 }, ran.ToString());
        Assert.Equal(expected, await Content("two"));

        await Export("SELECT * FROM one", new JsonFile(File("one.json")));
        using var json = System.Text.Json.JsonDocument.Parse(await System.IO.File.ReadAllTextAsync(File("one.json"), Timeout));
        Assert.Equal(2, json.RootElement.GetArrayLength());
        Assert.Equal(3, Directory.GetFiles(_files).Length);
        DeleteFiles();
    }

    [Fact]
    public async Task LeavesNoHalfFile()
    {
        System.IO.File.WriteAllText(File("a.csv"), "before");
        await using var session = await Open();
        var file = new CsvFile(File("a.csv"));
        var run = session.Export(Endless[^1], file);
        await Task.Delay(700, Timeout);
        run.Cancel();
        await Ends(run, QueryOutcome.Canceled);
        await Ends(session.Export("SELECT missing FROM t", new CsvFile(File("a.csv"))), QueryOutcome.Failed);
        Assert.Equal("before", await System.IO.File.ReadAllTextAsync(File("a.csv"), Timeout));
        Assert.Single(Directory.GetFiles(_files));
        await StillWorks(session);
        DeleteFiles();
    }

    [Fact]
    public async Task ImportsAllTheRowsOrTellsWhichOnesAreWrong()
    {
        var csv = new StringBuilder("id,n\n");
        for (var i = 2; i <= 1500; i++) csv.Append(i is 700 or 1400 ? $"{i - 1},5\n" : $"{i},5\n");
        csv.Append("too,many,values\n");
        var (all, _) = await InsertCsv(csv.ToString(), "t", ImportPolicy.AllOrNothing);
        Assert.Equal((ImportOutcome.Failed, 0L, 700L), (all.Outcome, all.Saved, all.Line));
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM t"));

        var (good, rejected) = await InsertCsv(csv.ToString(), "t", ImportPolicy.KeepGood);
        Assert.Equal((ImportOutcome.Complete, 1497L), (good.Outcome, good.Saved));
        Assert.Equal([700, 1400, 1501], rejected.Select(row => row.Line));
        Assert.Equal(1498, await Count("SELECT COUNT(*) FROM t"));
    }

    [Fact]
    public async Task RunsAScriptAsItSaysOrNothing()
    {
        const string rows = "INSERT INTO t VALUES (2, 2);\nINSERT INTO t VALUES (3, 3);\n";
        var failed = await RunScript(rows + "\nINSERT INTO t VALUES (3, 3); INSERT INTO t VALUES (4, 4)", ImportPolicy.AllOrNothing);
        Assert.Equal((ImportOutcome.Failed, 0L, 4L), (failed.Outcome, failed.Saved, failed.Line));
        Assert.Equal(1, await Count("SELECT COUNT(*) FROM t"));

        // The transactions of the file are respected.
        var kept = await RunScript($"BEGIN; {rows} COMMIT; BEGIN; INSERT INTO t VALUES (5, 5); INSERT INTO t VALUES (5, 5)", ImportPolicy.KeepGood);
        Assert.Equal((ImportOutcome.Failed, 2L), (kept.Outcome, kept.Saved));
        Assert.Equal(3, await Count("SELECT COUNT(*) FROM t"));
        var undone = await RunScript("BEGIN; DELETE FROM t; ROLLBACK; INSERT INTO t VALUES (6, 6);", ImportPolicy.KeepGood);
        Assert.Equal((ImportOutcome.Complete, 1L), (undone.Outcome, undone.Saved));
        Assert.Equal(4, await Count("SELECT COUNT(*) FROM t"));
    }

    [Fact]
    public async Task StopsAnImport()
    {
        await using var session = await OpenToWrite();
        using var cancel = new CancellationTokenSource(700);
        var script = new ScriptReader(new StringReader($"INSERT INTO t VALUES (2, 2); {EndlessWrite}"), session.Dialect.Syntax, false);
        var result = await session.ImportAsync(script, ImportPolicy.KeepGood, new(), cancel.Token);
        Assert.Equal((ImportOutcome.Canceled, 1L), (result.Outcome, result.Saved));
        Assert.Equal(2, await Count("SELECT COUNT(*) FROM t"));
        await StillWorks(session);
        Assert.Equal(QueryOutcome.Failed, (await Run(session, HiddenChange)).Outcome);
    }
}
