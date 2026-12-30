using System.Text;
using KinSQL.Core.Connections;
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
    public void WritesCsvForOtherPrograms()
    {
        byte[][] rows = [Row("-1234.50", "NULL", null), Row("1e5", null, null)];
        Assert.Equal("-1234,50;\"NULL\";NULL\r\n1e5;NULL;NULL\r\n", Write(new CsvFile(At("a.csv"), ';', header: false, point: ',', nothing: "NULL"), rows));
        // The decimals do not break the columns.
        Assert.StartsWith("\"-1234,50\",", Write(new CsvFile(At("a.csv"), ',', header: false, point: ','), rows));
        using var preview = new CsvFile(null, mark: true, header: false);
        preview.Start(Columns);
        preview.Add(rows[0]);
        Assert.Equal("-1234.50,NULL,\r\n", preview.Text());
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void WritesExcelWithoutChangingAValue()
    {
        ResultColumn[] columns = [new("n", "numeric", true), new("day", "date", false), new("at", "timestamp", false), new("text", "text", false), new("raw", "bytea", false)];
        using (var file = new XlsxFile(At("a.xlsx"), maxRows: 4))
        {
            file.Start(columns);
            Add(file, "-12.50", "2026-12-29", "2026-12-29 11:42:00", "=1+1 <&>\r\u0001 _x0041_");
            // What Excel would change is a text.
            Add(file, "12345678901234567890", "1850-01-01", "2026-12-29 11:42:00.123456", "");
            Add(file, "007", "infinity", "2026-12-29 11:42:00+02", null);
            Add(file, "NaN", null, null, "another sheet");
            file.Finish();
        }
        using var zip = System.IO.Compression.ZipFile.OpenRead(Assert.Single(Directory.GetFiles(_folder)));
        var first = Cells("xl/worksheets/sheet1.xml");
        Assert.Equal(["n", "day", "at", "text", "raw"], first[0].Select(cell => cell.Value));
        Assert.Equal([("-12.50", "", ""), ("46385", "", "1"), ("46385.4875", "", "2"), ("=1+1 <&>_x000D__x0001_ _x005F_x0041_", "inlineStr", ""), ("0x00FF", "inlineStr", "")], first[1]);
        Assert.Equal([("12345678901234567890", "inlineStr", ""), ("1850-01-01", "inlineStr", ""), ("2026-12-29 11:42:00.123456", "inlineStr", ""), ("", "inlineStr", ""), ("0x00FF", "inlineStr", "")], first[2]);
        Assert.Equal([("007", "inlineStr", ""), ("infinity", "inlineStr", ""), ("2026-12-29 11:42:00+02", "inlineStr", ""), ("", "", ""), ("0x00FF", "inlineStr", "")], first[3]);
        // The names are in each sheet.
        Assert.Equal(2, Cells("xl/worksheets/sheet2.xml").Count);
        foreach (var entry in zip.Entries) System.Xml.Linq.XDocument.Load(entry.Open());
        Assert.Contains("Data 2", new StreamReader(zip.GetEntry("xl/workbook.xml")!.Open()).ReadToEnd());

        using var tooLong = new XlsxFile(At("b.xlsx"));
        tooLong.Start(columns);
        Assert.Contains("text", Assert.Throws<NotSupportedException>(() => Add(tooLong, "1", null, null, new string('x', 40_000))).Message);

        static void Add(RowFile file, params ReadOnlySpan<string?> values)
        {
            var row = new RowWriter();
            foreach (var value in values)
            {
                if (value == null) row.Null();
                else row.Utf8(Encoding.UTF8.GetBytes(value));
            }
            row.Bytes([0, 255]);
            file.Add(row.Row);
        }

        List<List<(string Value, string Type, string Style)>> Cells(string name)
        {
            var sheet = System.Xml.Linq.XDocument.Load(zip.GetEntry(name)!.Open());
            var space = sheet.Root!.Name.Namespace;
            return [.. sheet.Descendants(space + "row").Select(row => row.Elements().Select(cell => (cell.Value, cell.Attribute("t")?.Value ?? "", cell.Attribute("s")?.Value ?? "")).ToList())];
        }
    }

    [Theory]
    [InlineData("128,50", ',', "128.50")]
    [InlineData("1.234.567,8", ',', "1234567.8")]
    [InlineData("-1,234.5", '.', "-1234.5")]
    [InlineData("+5", '.', "5")]
    [InlineData(".5", '.', "0.5")]
    [InlineData("1e-3", '.', "1e-3")]
    // It could be another number.
    [InlineData("1,234", '.', null)]
    [InlineData("1.234", ',', null)]
    [InlineData("1,23,456.0", '.', null)]
    [InlineData("€ 5", '.', null)]
    [InlineData("-", '.', null)]
    [InlineData("1e", '.', null)]
    [InlineData("", '.', null)]
    public void ReadsNumbersOfAFile(string text, char point, string? expected) => Assert.Equal(expected, CsvValues.Number(text, point));

    [Theory]
    [InlineData("29/12/2026", DateOrder.DayFirst, "2026-12-29")]
    [InlineData("12-29-2026 9:05", DateOrder.MonthFirst, "2026-12-29 9:05")]
    [InlineData("2026-12-29T11:42:00.5+02:00", DateOrder.DayFirst, "2026-12-29 11:42:00.5+02:00")]
    [InlineData("1.2.2026", DateOrder.DayFirst, "2026-02-01")]
    [InlineData("31/11/2026", DateOrder.DayFirst, null)]
    [InlineData("29/02/2026", DateOrder.DayFirst, null)]
    [InlineData("29/12/26", DateOrder.DayFirst, null)]
    [InlineData("29/12/2026", DateOrder.MonthFirst, null)]
    [InlineData("29/12/2026", DateOrder.YearFirst, null)]
    [InlineData("29/12/2026 25:00", DateOrder.DayFirst, null)]
    [InlineData("tomorrow", DateOrder.DayFirst, null)]
    public void ReadsDatesOfAFile(string text, DateOrder order, string? expected) => Assert.Equal(expected, CsvValues.Date(text, order));

    [Fact]
    public void ChecksAWholeFile()
    {
        TableColumn id = new("id", "bigint", false, null, false), name = new("name", "varchar(5)", false, null, false), total = new("total", "decimal(9,2)", true, null, false), day = new("day", "date", true, null, false);
        TableColumn?[] columns = [id, name, null, total, day];
        const string Text = "a;b;c;d;e\n1;Lucía;x;128,50;29/12/2026\n2.5;Ana;x;1;01/02/2026\n3;;x;;\n4;Valentina;x;1,5;31/11/2026\n5;Eva\n6;Ana;;9;30/11/2026\n";
        var (style, isSure) = CsvValues.Guess(Read(Text, ';').Skip(1).Where(row => row.Length == 5).SelectMany(row => new[] { (row[0], id), (row[3], total), (row[4], day) }), DateOrder.MonthFirst);
        Assert.Equal((new ValueStyle(DateOrder.DayFirst, ','), true), (style, isSure));
        Assert.Equal((DateOrder.DayFirst, false), (CsvValues.Guess([("01/02/2026", day)], DateOrder.DayFirst).Style.Dates, CsvValues.Guess([("01/02/2026", day)], DateOrder.DayFirst).IsSure));

        var report = CsvReport.Read(new CsvReader(new StringReader(Text), ';'), columns, true, style, true, _ => { }, TestContext.Current.CancellationToken);
        Assert.Equal((6L, 4L, 1L), (report.Rows, report.Wrong, report.OtherCount));
        // With a comma for the decimals, 2.5 is not a number.
        Assert.Equal([CsvProblem.NotANumber, CsvProblem.Missing, CsvProblem.None, CsvProblem.None, CsvProblem.NotADate], report.Columns.Select(column => column.Problem));
        Assert.Equal(("31/11/2026", 5L), (report.Columns[4].Example, report.Columns[4].Lines.Single()));
        Assert.Equal((3L, 2L), (report.Columns[1].Right, report.Columns[1].Wrong));
        Assert.Equal(CsvProblem.NotAnInteger, CsvValues.Read("2,5", id, style).Problem);
        Assert.Equal(CsvProblem.TooLong, CsvValues.Read("Valentina", name, style).Problem);

        var inserter = new RowInserter(PostgreSqlDialect.Instance, "public", "t", columns, true, style: style);
        Assert.EndsWith("VALUES (1, 'Lucía', '128.50', '2026-12-29')", inserter.Preview([["1", "Lucía", "x", "128,50", "29/12/2026"], ["x", "Ana", "", "1", null]]));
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
