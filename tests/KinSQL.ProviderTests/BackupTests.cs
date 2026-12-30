using KinSQL.Core.Backups;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Transfer;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>The ones with a server need the programs of the engine. KINSQL_TEST_CLIENTS says other folders where they are.</summary>
public abstract partial class ProviderTests
{
    protected virtual string CopiedDatabase => Settings.Database;

    private async Task<BackupProgram?> Tool(bool restores)
    {
        var maker = Provider.Backups;
        if (maker.Programs(restores).Count == 0) return null;
        var folders = (Environment.GetEnvironmentVariable("KINSQL_TEST_CLIENTS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        await using var session = await Open();
        var program = maker.Choose(await ToolProcess.FindAsync(maker.Programs(restores), "", [.. folders.Select(folder => folder.Replace('\\', '/')), .. maker.UsualFolders], Timeout), session.ServerVersion);
        if (program == null) Assert.Skip($"There is no {string.Join(" nor ", maker.Programs(restores))} in this computer");
        return program;
    }

    [Fact]
    public async Task CopiesADatabaseAndRestoresIt()
    {
        await MakeAShop();
        await Admin("INSERT INTO clients VALUES (4, 'Ñandú \\ '' ; \"x\"')");
        var maker = Provider.Backups;
        var (program, reader) = (await Tool(false), await Tool(true));
        var folder = Directory.CreateTempSubdirectory("copies ñ ");
        try
        {
            foreach (var format in maker.Formats)
            {
                var path = Path.Combine(folder.FullName, $"a copy.{format}");
                var request = new BackupRequest(path, BackupContent.All, format, CopiedDatabase, []);
                if (program != null) Assert.DoesNotContain(maker.Arguments(request, Settings, program), argument => argument.Contains(Settings.Password));
                await maker.CreateAsync(request, Settings, program, reader, null, Timeout);
                Assert.True(new FileInfo(path).Length > 1000);
                Assert.Equal([path], Directory.GetFiles(folder.FullName, "a copy*").Where(file => file.EndsWith(format.ToString())));

                // Something is lost, and it comes back.
                await Admin("DELETE FROM sales");
                await Admin("UPDATE clients SET name = 'nobody'");
                if (maker.Restores(format)) await maker.RestoreAsync(new(path, CopiedDatabase, true, true), Settings with { CanWrite = true }, reader, Timeout);
                else
                {
                    if (Provider.Id == "postgresql") await Admin("DROP TABLE sales; DROP TABLE cards; DROP TABLE clients; DROP TABLE t");
                    await using var session = await OpenToWrite();
                    using var file = new StreamReader(path);
                    var progress = new ImportProgress();
                    var result = await session.ImportAsync(new ScriptReader(file, session.Dialect.Syntax, session.Dialect.HasClientCommands), ImportPolicy.KeepGood, progress, Timeout);
                    Assert.True(result.Outcome == ImportOutcome.Complete, result.ToString());
                }
                Assert.Equal(5, await Count("SELECT COUNT(*) FROM sales"));
                Assert.Equal(1, await Count("SELECT COUNT(*) FROM clients WHERE name LIKE 'Ñandú%;%'"));
                Assert.Equal(0, await Count("SELECT COUNT(*) FROM clients WHERE name = 'nobody'"));
            }

            if (maker.HasParts)
            {
                // Only how one table is.
                var path = Path.Combine(folder.FullName, "structure.sql");
                await maker.CreateAsync(new(path, BackupContent.Structure, BackupFormat.Sql, CopiedDatabase, [new(Schema, "clients", ObjectKind.Table)]), Settings, program, reader, null, Timeout);
                var text = await System.IO.File.ReadAllTextAsync(path, Timeout);
                Assert.Contains("clients", text);
                Assert.DoesNotContain("sales", text);
                Assert.DoesNotContain("Coco", text);
            }
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task ACopyThatFailsLeavesWhatThereWas()
    {
        var maker = Provider.Backups;
        var (program, reader) = (await Tool(false), await Tool(true));
        var folder = Directory.CreateTempSubdirectory("copies");
        try
        {
            var path = Path.Combine(folder.FullName, "copy");
            await System.IO.File.WriteAllTextAsync(path, "the one of yesterday", Timeout);
            var wrong = Provider.IsFile ? Settings with { Database = path } : Settings with { Password = "not this" };
            var error = await Assert.ThrowsAnyAsync<Exception>(() => maker.CreateAsync(new(path, BackupContent.All, maker.Formats[0], CopiedDatabase, []), wrong, program, reader, null, Timeout));
            Assert.DoesNotContain("not this", error.Message);
            using var stopped = new CancellationTokenSource();
            stopped.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => maker.CreateAsync(new(path, BackupContent.All, maker.Formats[0], CopiedDatabase, []), Settings, program, reader, null, stopped.Token));
            Assert.Equal([path], Directory.GetFiles(folder.FullName));
            Assert.Equal("the one of yesterday", await System.IO.File.ReadAllTextAsync(path, Timeout));

            // What is not a copy changes nothing.
            if (maker.Restores(maker.Formats[0]))
            {
                await Assert.ThrowsAsync<BackupFailedException>(() => maker.RestoreAsync(new(path, CopiedDatabase, true, true), Settings with { CanWrite = true }, reader, Timeout));
                Assert.Equal(1, await Count("SELECT COUNT(*) FROM t"));
            }
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
