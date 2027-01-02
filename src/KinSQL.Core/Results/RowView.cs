using System.Text;

namespace KinSQL.Core.Results;

/// <summary>One row of a result. It stays valid while it is referenced.</summary>
public readonly struct RowView(ReadOnlyMemory<byte> data)
{
    /// <summary>Goes over the cells in order, without copying them.</summary>
    public CellReader Cells() => new(data.Span);

    /// <summary>One cell, that can be kept and given to another thread.</summary>
    public CellValue Cell(int column)
    {
        var cells = Cells();
        for (var i = 0; i <= column; i++) cells.Next();
        return new(data.Slice(cells.Position - cells.Value.Length, cells.Value.Length), cells.IsNull, cells.IsBinary);
    }

    public static int Size(ReadOnlySpan<byte> data, int columns)
    {
        var cells = new CellReader(data);
        for (var i = 0; i < columns; i++) cells.Next();
        return cells.Position;
    }
}

public ref struct CellReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;

    public int Position { get; private set; }
    public bool IsNull { get; private set; }
    public bool IsBinary { get; private set; }
    public ReadOnlySpan<byte> Value { get; private set; }

    public void Next()
    {
        uint length = 0;
        for (var shift = 0; ; shift += 7)
        {
            var part = _data[Position++];
            length |= (uint)(part & 0x7f) << shift;
            if (part < 0x80) break;
        }
        IsNull = length == 0;
        IsBinary = !IsNull && ((length - 1) & 1) == 1;
        Value = IsNull ? default : _data.Slice(Position, (int)((length - 1) >> 1));
        Position += Value.Length;
    }

    /// <summary>The current cell as text. Bytes are written as 0x… like MySQL reads them.</summary>
    /// <param name="maxLength">The most characters to return. The rest is replaced by an ellipsis.</param>
    public readonly string Text(int maxLength = int.MaxValue)
    {
        if (IsBinary)
        {
            var most = maxLength == int.MaxValue ? int.MaxValue : maxLength / 2;
            return Value.Length <= most
                ? "0x" + Convert.ToHexString(Value)
                : "0x" + Convert.ToHexString(Value[..most]) + "…";
        }
        // Four bytes are the most that a character takes. Cutting one in two only
        // shows a replacement character, and that is cut off below.
        if (maxLength == int.MaxValue || Value.Length <= maxLength) return Encoding.UTF8.GetString(Value);
        var start = Encoding.UTF8.GetString(Value[..(int)Math.Min(Value.Length, (maxLength + 1L) * 4)]);
        if (start.Length <= maxLength) return start;
        var end = char.IsHighSurrogate(start[maxLength - 1]) ? maxLength - 1 : maxLength;
        return start[..end] + "…";
    }
}
