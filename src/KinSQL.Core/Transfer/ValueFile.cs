using System.Buffers;
using KinSQL.Core.Results;

namespace KinSQL.Core.Transfer;

/// <summary>One value, byte by byte and nothing else. A text is in UTF-8.</summary>
public sealed class ValueFile : RowFile
{
    private const int Part = 128 * 1024;

    private ValueFile(string path) : base(path) { }

    public static void Save(string path, CellValue value)
    {
        using var file = new ValueFile(path);
        file.Write(value.Bytes.Span);
        file.Finish();
    }

    private void Write(ReadOnlySpan<byte> value)
    {
        for (var at = 0; at < value.Length; at += Part)
        {
            Output.Write(value.Slice(at, Math.Min(Part, value.Length - at)));
            Flush();
        }
    }

    protected override void WriteStart() { }

    protected override void WriteRow(CellReader cells, long row)
    {
        cells.Next();
        Write(cells.Value);
    }
}
