using KinSQL.Core.Results;
using Xunit;

namespace KinSQL.Tests;

public class ResultStoreTests
{
    private static readonly ResultColumn[] Columns =
        [new("id", "BIGINT", false, true), new("name", "VARCHAR", false, false), new("data", "BLOB", true, false)];

    private static void Fill(ResultStore store, int from, int count)
    {
        var row = new RowWriter();
        for (var i = from; i < from + count; i++)
        {
            row.Clear();
            row.Format(i);
            if (i % 3 == 0) row.Null();
            else row.Text($"Cúcuta {i}");
            row.Bytes([(byte)i, 0xff]);
            store.Add(row);
        }
    }

    private static void Check(ResultStore store, long i)
    {
        Assert.True(store.TryRead(i, out var row));
        var cells = row.Cells();
        cells.Next();
        Assert.Equal(i.ToString(), cells.Text(false));
        cells.Next();
        Assert.Equal(i % 3 == 0, cells.IsNull);
        if (i % 3 != 0) Assert.Equal($"Cúcuta {i}", cells.Text(false));
        cells.Next();
        Assert.Equal($"0x{(byte)i:X2}FF", cells.Text(true));
    }

    [Fact]
    public void ReadsAnyRowOfMany()
    {
        using var store = new ResultStore(Columns);
        Fill(store, 0, 500_000);
        Assert.Equal(500_000, store.RowCount);
        Assert.True(store.BytesOnDisk > 0);
        var random = new Random(1);
        for (var n = 0; n < 2_000; n++) Check(store, random.Next(500_000));
        foreach (var i in new[] { 0, 1, 499_999 }) Check(store, i);
        for (var i = 400_000; i < 420_000; i++) Check(store, i);
        Assert.InRange(store.CachedBytes, 1, 8 * 1024 * 1024);
        Assert.False(store.TryRead(500_000, out _));
        Assert.False(store.TryRead(-1, out _));
    }

    [Fact]
    public void SmallResultsDoNotTouchTheDisk()
    {
        using var store = new ResultStore(Columns);
        Fill(store, 0, 500);
        Assert.Equal(0, store.BytesOnDisk);
        Check(store, 499);
    }

    [Fact]
    public async Task ReadsWhileRowsArrive()
    {
        using var store = new ResultStore(Columns);
        var writing = Task.Run(() => Fill(store, 0, 300_000), TestContext.Current.CancellationToken);
        var random = new Random(2);
        while (!writing.IsCompleted)
        {
            var count = store.RowCount;
            if (count == 0) continue;
            Check(store, count - 1);
            Check(store, random.NextInt64(count));
        }
        await writing;
    }

    [Fact]
    public void KeepsRowsLargerThanAPage()
    {
        using var store = new ResultStore(Columns);
        Fill(store, 0, 10);
        var row = new RowWriter();
        row.Format(10);
        row.Text(new string('ñ', 300_000));
        row.Null();
        store.Add(row);
        Fill(store, 11, 10_000);
        Check(store, 9);
        Check(store, 11);
        Assert.True(store.TryRead(10, out var big));
        var cells = big.Cells();
        cells.Next();
        cells.Next();
        Assert.Equal(300_000, cells.Text(false).Length);
        Assert.Equal(new string('ñ', 20) + "…", cells.Text(false, 20));
    }

    [Fact]
    public void StopsAtTheLimitAndKeepsWhatItHas()
    {
        using var store = new ResultStore(Columns, maxBytes: 200_000);
        Assert.Throws<ResultTooLargeException>(() => Fill(store, 0, 100_000));
        Assert.InRange(store.RowCount, 5_000, 99_999);
        Check(store, 0);
        Check(store, store.RowCount - 1);
    }

    [Fact]
    public void TheFileIsEncryptedAndDeleted()
    {
        string path;
        using (var file = new PageFile())
        {
            var text = "Cliente secreto Cliente secreto"u8;
            var offset = file.Write(text);
            Assert.Equal(text, file.Read(offset, text.Length));
            Assert.DoesNotContain("secreto", file.RawText());
            path = file.Path;
            // Windows locks it. In the others it has no name from the start, so nobody can open it.
            if (OperatingSystem.IsWindows()) Assert.Throws<IOException>(() => File.ReadAllBytes(path));
            else Assert.False(File.Exists(path));
        }
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void ShortensLongTextWithoutBreakingCharacters()
    {
        var row = new RowWriter();
        row.Text("ab😀cd");
        row.Text("abcd");
        var cells = new CellReader(row.Row);
        cells.Next();
        Assert.Equal("ab…", cells.Text(false, 3));
        cells.Next();
        Assert.Equal("abcd", cells.Text(false, 4));
        Assert.Equal("abc…", cells.Text(false, 3));
    }
}
