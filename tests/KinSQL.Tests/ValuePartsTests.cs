using System.Text;
using KinSQL.Core.Results;
using Xunit;

namespace KinSQL.Tests;

/// <summary>A value whole: what it is, and the parts in which it is read.</summary>
public class ValuePartsTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static (ValueKind Kind, JsonProblem? Problem) Recognize(string? text, string type = "text")
    {
        var kind = CellValue.Of(text).Recognize(type, out var problem, Stop);
        return (kind, problem);
    }

    private static string Indented(string json) => new JsonParts(Encoding.UTF8.GetBytes(json), Stop).All(int.MaxValue, Stop)!;

    [Fact]
    public void TellsApartWhatLooksTheSameInACell()
    {
        Assert.Equal(ValueKind.Null, Recognize(null).Kind);
        Assert.Equal(ValueKind.Empty, Recognize("").Kind);
        Assert.Equal(ValueKind.Spaces, Recognize("  \t\n\u00a0\u3000").Kind);
        Assert.Equal(ValueKind.Text, Recognize("NULL").Kind);
        Assert.Equal(ValueKind.Text, Recognize("\0").Kind);
        Assert.Equal(ValueKind.Binary, new CellValue(new byte[] { 0, 0 }, IsBinary: true).Recognize("bytea", out _, Stop));
        Assert.Equal(ValueKind.Binary, new CellValue(default, IsBinary: true).Recognize("bytea", out _, Stop));
    }

    [Fact]
    public void FindsAJsonAlsoInAColumnOfText()
    {
        Assert.Equal((ValueKind.Json, null), Recognize(" {\"a\": 1}"));
        Assert.Equal((ValueKind.Json, null), Recognize("[]", "longtext"));
        Assert.Equal((ValueKind.Json, null), Recognize("[1, 2.50]"));
        Assert.Equal((ValueKind.Json, null), Recognize("123456789012345678901234567890", "jsonb"));
        Assert.Equal((ValueKind.Json, null), Recognize("null", "json"));
        // A number is a JSON too, but nobody thinks of it as one.
        Assert.Equal((ValueKind.Text, null), Recognize("12"));
        // The lists of PostgreSQL, a note between brackets and a template are not a wrong JSON.
        Assert.Equal((ValueKind.Text, null), Recognize("{\"a b\",c}", "text[]"));
        Assert.Equal((ValueKind.Text, null), Recognize("{\"{\\\"a\\\": 1}\"}", "jsonb[]"));
        Assert.Equal((ValueKind.Text, null), Recognize("[urgent] call them"));
        Assert.Equal((ValueKind.Text, null), Recognize("[1] call them"));
        Assert.Equal((ValueKind.Text, null), Recognize("{name}, hello"));
    }

    [Theory]
    [InlineData("{\"a\": 1,}", 1, 9)]
    [InlineData("{\"a\": 1,\n \"b\": 01}", 2, 8)]
    [InlineData("[\"a\"", 1, 5)]
    [InlineData("{\"a\": NaN}", 1, 7)]
    [InlineData("[{}] and more", 1, 6)]
    public void SaysWhereAJsonIsWrong(string text, int line, int place)
    {
        var (kind, problem) = Recognize(text);
        Assert.Equal(ValueKind.Text, kind);
        Assert.Equal(new JsonProblem(line, place), problem);
    }

    [Fact]
    public void OnlyTheSpacesOfAJsonChange()
    {
        const string json = """{"z":123456789012345678901234567890,"a":1.10,"a":-0.0e+10,"e":{},"l":[ ],"n":[1,[2,{"b":null}]],"t":"a\"b\\","u":"\u00e9 é 👩‍👩‍👧 é","f" : false}""";
        Assert.Equal("""
            {
              "z": 123456789012345678901234567890,
              "a": 1.10,
              "a": -0.0e+10,
              "e": {},
              "l": [],
              "n": [
                1,
                [
                  2,
                  {
                    "b": null
                  }
                ]
              ],
              "t": "a\"b\\",
              "u": "\u00e9 é 👩‍👩‍👧 é",
              "f": false
            }
            """.ReplaceLineEndings("\n"), Indented(json));
        Assert.Equal("\"only a text\"", Indented(" \"only a text\" "));
        Assert.Equal("[]", Indented("[]"));
    }

    [Fact]
    public void TheColorsOfAJsonAreTheOnesOfItsPieces()
    {
        var part = new JsonParts("""{"a":"x","b":[1,true]}"""u8.ToArray(), Stop).Read(0);
        var pieces = part.Marks.Where(mark => mark.Kind != MarkKind.Sign).Select(mark => (part.Text[mark.Start..mark.End], mark.Kind));
        Assert.Equal([("\"a\"", MarkKind.Name), ("\"x\"", MarkKind.String), ("\"b\"", MarkKind.Name), ("1", MarkKind.Number), ("true", MarkKind.Word)], pieces);
    }

    /// <summary>A random JSON, with texts and numbers longer than a part, is the same after taking away its spaces.</summary>
    [Fact]
    public void TheEndOfAPartNeverLosesAnything()
    {
        var random = new Random(7);
        for (var round = 0; round < 12; round++)
        {
            var json = new StringBuilder();
            Add(json, 0);
            var bytes = Encoding.UTF8.GetBytes(json.ToString());
            Assert.Null(JsonParts.Check(bytes, Stop));
            var parts = new JsonParts(bytes, Stop);
            var (next, seen) = (0L, new StringBuilder());
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts.Read(i);
                Assert.Equal(next, part.First);
                Assert.InRange(part.Text.Length, 1, 80_000);
                Assert.DoesNotContain('\uFFFD', part.Text);
                Assert.All(part.Marks, mark => Assert.InRange(mark.End, mark.Start + 1, part.Text.Length));
                next = part.End;
                foreach (var mark in part.Marks) seen.Append(part.Text.AsSpan(mark.Start, mark.End - mark.Start));
            }
            Assert.Equal(bytes.Length, next);
            Assert.Equal(json.ToString(), seen.Replace(": ", ":").ToString());
        }

        void Add(StringBuilder to, int depth)
        {
            var kind = depth == 0 ? 0 : random.Next(depth > 5 ? 4 : 7);
            if (kind is 0 or 4 or 5)
            {
                var count = depth == 0 ? 40 : random.Next(6);
                to.Append(kind == 5 ? '[' : '{');
                for (var i = 0; i < count; i++)
                {
                    if (i > 0) to.Append(',');
                    if (kind != 5) to.Append("\"n").Append(random.Next(3)).Append("\":");
                    Add(to, depth + 1);
                }
                to.Append(kind == 5 ? ']' : '}');
            }
            else if (kind == 1) to.Append(random.Next(20) == 0 ? new string('7', 200_000) : "-12.50E+3");
            else if (kind == 2) to.Append("null");
            else
            {
                to.Append('"');
                var length = random.Next(15) == 0 ? 90_000 : random.Next(30);
                for (var i = 0; i < length; i++) to.Append(random.Next(6) switch { 0 => "\\\\", 1 => "\\\"", 2 => "é", 3 => "👍🏽", 4 => "a", _ => "}" });
                to.Append('"');
            }
        }
    }

    [Fact]
    public void ManyBracketsInsideOthersDoNotFillTheMemory()
    {
        var json = Encoding.UTF8.GetBytes(new string('[', 300_000) + new string(']', 300_000));
        Assert.Equal(ValueKind.Json, new CellValue(json).Recognize("text", out _, Stop));
        var parts = new JsonParts(json, Stop);
        Assert.True(parts.Count > 10);
        Assert.Equal(600_000, parts.Read(parts.Count - 1).End);
    }

    [Theory]
    [InlineData("a line of the text\r\n")]
    [InlineData("without lines é 👩‍👩‍👧 ")]
    [InlineData("字")]
    [InlineData("e\u0301")]
    [InlineData("\0\u0001")]
    public void APartOfATextNeverBreaksACharacter(string piece)
    {
        var text = string.Concat(Enumerable.Repeat(piece, 300_000 / piece.Length));
        var parts = new TextParts(Encoding.UTF8.GetBytes(text));
        Assert.True(parts.Count > 2);
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts.Read(i).Text;
            Assert.DoesNotContain('\uFFFD', part);
            Assert.False(part[0] is '\u0301' or '\n' or '\u200d', $"{i}");
        }
        Assert.Equal(text, parts.All(int.MaxValue, Stop));
        Assert.Null(parts.All(1000, Stop));
    }

    [Fact]
    public void BytesHaveTheirPlaceAndTheirCharacters()
    {
        byte[] bytes = [0, 0, (byte)'K', (byte)'i', (byte)'n', 0x7F, 0xFF, (byte)'~', 0x20, (byte)'.', 0x0A];
        Assert.Equal("00000000  00 00 4B 69 6E 7F FF 7E  ..Kin..~\n00000008  20 2E 0A                  ..", new HexParts(bytes, 8).Read(0).Text);
        Assert.Equal("00000000  00 00 4B 69 6E 7F FF 7E  20 2E 0A                 ..Kin..~ ..", new HexParts(bytes, 16).Read(0).Text);

        var large = new byte[1_000_003];
        new Random(1).NextBytes(large);
        var parts = new HexParts(large, 16);
        var next = 0L;
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts.Read(i);
            Assert.Equal(next, part.First);
            next = part.End;
            Assert.StartsWith($"{part.First:X8}  {large[part.First]:X2} ", part.Text);
        }
        Assert.Equal(large.Length, next);
    }

    [Fact]
    public void AnEditedValueIsReadAsItWillBeSaved()
    {
        Assert.Equal([0, 255], CellValue.Of("0x00fF", wasBinary: true).Bytes.ToArray());
        Assert.False(CellValue.Of("0x00FF").IsBinary);
        Assert.False(CellValue.Of("0x0", wasBinary: true).IsBinary);
        Assert.Equal(4, CellValue.Of("é👍a\u0301").CountCharacters());
        Assert.Equal("0x00FF", CellValue.Of("0x00FF", wasBinary: true).Text());
    }
}
