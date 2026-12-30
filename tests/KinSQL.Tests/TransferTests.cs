using System.Text;
using KinSQL.Core.Results;
using KinSQL.Core.Transfer;
using KinSQL.Provider.MySql;
using KinSQL.Provider.PostgreSql;
using Xunit;

namespace KinSQL.Tests;

public sealed class TransferTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("kinsql-test-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string At(string name) => Path.Combine(_folder, name);

    private static readonly ResultColumn[] Columns = [new("id", "integer", true), new("a \"b\"", "text", false), new("id", "bytea", false)];

    private static byte[] Row(string? number, string? text, byte[]? bytes)
    {
        var row = new RowWriter();
        foreach (var value in (string?[])[number, text])
        {
            if (value == null) row.Null();
            else row.Utf8(Encoding.UTF8.GetBytes(value));
        }
        if (bytes == null) row.Null();
        else row.Bytes(bytes);
        return row.Row.ToArray();
    }

    private string Write(RowFile file, params byte[][] rows)
    {
        using (file)
        {
            file.Start(Columns);
            foreach (var row in rows) file.Add(row);
            file.Finish();
        }
        return File.ReadAllText(Assert.Single(Directory.GetFiles(_folder)));
    }

    private static readonly byte[][] Rows = [Row("1", "x, \"y\"\n", [0, 255]), Row(null, "", []), Row("-2", null, null), Row("NaN", " ñ\\\u0001", null)];

    [Fact]
    public void WritesCsv() => Assert.Equal("id,\"a \"\"b\"\"\",id\r\n1,\"x, \"\"y\"\"\n\",0x00FF\r\n,\"\",0x\r\n-2,,\r\nNaN,\" ñ\\\u0001\",\r\n", Write(new CsvFile(At("a.csv")), Rows));

    [Fact]
    public void WritesJson()
    {
        var text = Write(new JsonFile(At("a.json")), Rows);
        using var json = System.Text.Json.JsonDocument.Parse(text);
        Assert.Equal(["{\"id\": 1, \"a \\\"b\\\"\": \"x, \\\"y\\\"\\n\", \"id_2\": \"0x00FF\"}", "NaN", " ñ\\\u0001"],
            [json.RootElement[0].GetRawText(), json.RootElement[3].GetProperty("id").GetString(), json.RootElement[3].GetProperty("a \"b\"").GetString()]);
        Assert.Equal("[\n]\n", Empty(new JsonFile(At("a.json"))));
    }

    private string Empty(RowFile file) => Write(file);

    [Theory]
    [InlineData("0", true)]
    [InlineData("-0.50", true)]
    [InlineData("1e+30", true)]
    [InlineData("007", false)]
    [InlineData("1.", false)]
    [InlineData("-", false)]
    [InlineData("Infinity", false)]
    public void KeepsTheDigitsOfANumberInJson(string number, bool isNumber) =>
        Assert.Contains($"\"id\": {(isNumber ? number : $"\"{number}\"")},", Write(new JsonFile(At("a.json")), Row(number, null, null)));

    [Fact]
    public void WritesSql()
    {
        Assert.Equal("INSERT INTO shop.t (id, `a \"b\"`, id) VALUES\n('1', 'x, \"y\"\n', X'00FF'),\n(NULL, '', X''),\n('-2', NULL, NULL),\n('NaN', ' ñ\\\\\u0001', NULL);\n",
            Write(new SqlFile(At("a.sql"), MySqlDialect.Instance, "shop.t"), Rows).Replace("(1,", "('1',").Replace("(-2,", "('-2',"));
        // Not all the rows in only one statement.
        var many = Write(new SqlFile(At("a.sql"), PostgreSqlDialect.Instance, "t"), [.. Enumerable.Range(0, 1001).Select(i => Row($"{i}", "a", null))]);
        Assert.Equal(3, many.Split("INSERT INTO").Length - 1);
        Assert.Equal(3, many.Count(c => c == ';'));
    }

    [Fact]
    public void KeepsTheOldFileUntilTheNewOneIsWhole()
    {
        File.WriteAllText(At("a.csv"), "before");
        using (var file = new CsvFile(At("a.csv")))
        {
            file.Start(Columns);
            file.Add(Rows[0]);
        }
        Assert.Equal("before", File.ReadAllText(Assert.Single(Directory.GetFiles(_folder))));
    }

    private static List<string?[]> Read(string text, char separator = ',')
    {
        var reader = new CsvReader(new StringReader(text), separator);
        var (rows, values) = (new List<string?[]>(), new List<string?>());
        while (reader.Read(values)) rows.Add([.. values]);
        return rows;
    }

    [Fact]
    public void ReadsCsv()
    {
        Assert.Equal([["a", null, ""], ["x, \"y\"\n", " b ", null]], Read("a,,\"\"\r\n\r\n\"x, \"\"y\"\"\n\", b ,"));
        Assert.Equal([["1", "2,3"], ["4"]], Read("1;2,3\n4\n", ';'));
        Assert.Empty(Read(""));
        Assert.Equal(2, Assert.Throws<CsvException>(() => Read("a\nb,\"c\nd")).Line);
        Assert.Throws<CsvException>(() => Read("\"a\"b"));
        Assert.Equal([',', ';', '\t', ','], new[] { "a,b;c,d", "a;\"b,,,\"\n,,,", "a\tb", "a" }.Select(CsvReader.Guess));
    }

    [Fact]
    public void KnowsTheLineOfEachRow()
    {
        var reader = new CsvReader(new StringReader("a\r\n\"b\nb\"\r\n\r\nc"), ',');
        var (lines, values) = (new List<long>(), new List<string?>());
        while (reader.Read(values)) lines.Add(reader.Line);
        Assert.Equal([1, 2, 5], lines);
    }

    [Fact]
    public void ReadsStatementsLongerThanItsBuffer()
    {
        var large = new string('x', 700_000);
        var script = new ScriptReader(new StringReader($"select 1;\n\nselect '{large};';\n-- end\nselect 3"), PostgreSqlDialect.Instance.Syntax, true);
        var read = new List<(long, int)>();
        while (script.Read()) read.Add((script.Line, script.Text.Length));
        Assert.Equal([(1L, 8), (3L, large.Length + 10), (5L, 8)], read);
    }

    [Theory]
    [InlineData("SET sql_mode = 'NO_BACKSLASH_ESCAPES'")]
    [InlineData("/*!40101 SET SQL_MODE='NO_BACKSLASH_ESCAPES' */")]
    [InlineData("/*!40101 COMMIT */")]
    [InlineData("SAVEPOINT a")]
    public void RefusesWhatItCannotFollow(string sql) =>
        Assert.Throws<ScriptException>(() => ScriptSummary.Read(new ScriptReader(new StringReader($"select 1;\n{sql};"), MySqlDialect.Instance.Syntax, false), MySqlDialect.Instance, TestContext.Current.CancellationToken));

    [Fact]
    public void DoesNotTakeACommentOfADumpForSomethingElse() =>
        Assert.Equal(new ScriptSummary(3, 1, 1), ScriptSummary.Read(new ScriptReader(
            new StringReader("/*!40101 SET NAMES utf8 */; /*!40000 ALTER TABLE t DISABLE KEYS */; SET autocommit=0; LOCK TABLES t WRITE; UNLOCK TABLES; DELETE FROM t;"),
            MySqlDialect.Instance.Syntax, false), MySqlDialect.Instance, TestContext.Current.CancellationToken));
}
