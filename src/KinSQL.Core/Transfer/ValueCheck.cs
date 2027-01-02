using System.Buffers;
using System.Globalization;
using System.Text;
using KinSQL.Core.Results;

namespace KinSQL.Core.Transfer;

/// <summary>
/// Says of each value whether a column admits it, and whether it would be kept as it is. It only looks at the value: what the server decides with
/// other rows or with its own rules is not here.
/// </summary>
/// <param name="needsValue">It does not admit NULL.</param>
internal sealed class ValueCheck(ColumnType from, ColumnType to, bool needsValue)
{
    private readonly byte[][] _choices = [.. to.Choices.Select(Encoding.UTF8.GetBytes)];
    private byte[] _digits = new byte[256];
    private byte[] _other = new byte[64];

    /// <returns>Why it does not fit, or whether it would end being another one.</returns>
    public (CsvProblem Problem, bool Changes) Check(in CellReader cell)
    {
        if (cell.IsNull) return (needsValue ? CsvProblem.Missing : CsvProblem.None, false);
        var value = cell.Value;
        // In SQLite there can be bytes in any column, and they stay as they are.
        if (cell.IsBinary && to.Family != TypeFamily.Bytes) return (to.IsAny || to.Family is TypeFamily.Other or TypeFamily.Text ? CsvProblem.None : CsvProblem.NotAChoice, false);
        switch (to.Family)
        {
            case TypeFamily.Integer or TypeFamily.Decimal or TypeFamily.Real: return Number(value);
            case TypeFamily.AnyNumber or TypeFamily.AnyReal: return (CsvProblem.None, ChangesInAny(value));
            case TypeFamily.Text: return Text(value);
            case TypeFamily.Bytes when !cell.IsBinary: return (CsvProblem.NotAChoice, false);
            case TypeFamily.Bytes: return (value.Length > to.Length ? CsvProblem.TooLong : CsvProblem.None, to.IsPadded && value.Length < to.Length);
            case TypeFamily.Date or TypeFamily.Moment or TypeFamily.Time: return Clock(value);
            case TypeFamily.Boolean when from.Family != TypeFamily.Boolean: return (IsBoolean(value) ? CsvProblem.None : CsvProblem.NotAChoice, false);
            case TypeFamily.Choice or TypeFamily.Other when _choices.Length > 0: return (IsChoice(value) ? CsvProblem.None : CsvProblem.NotAChoice, false);
            case TypeFamily.Choices:
                foreach (var part in value.Split((byte)','))
                {
                    if (value.Length > 0 && !IsChoice(value[part])) return (CsvProblem.NotAChoice, false);
                }
                return default;
            default: return default;
        }
    }

    /// <summary>
    /// A value as the key of the destination compares it, as far as it is sure: a number without the zeros that do not count. What is equal here is
    /// equal there. The other way is only true if the column does not take different texts as equal.
    /// </summary>
    public void AddToKey(in CellReader cell, IncrementalKey key)
    {
        var value = cell.Value;
        if ((to.IsNumber || to.Family is TypeFamily.AnyNumber or TypeFamily.AnyReal) && !cell.IsBinary && NumberText.TryRead(value, Space(ref _digits, value.Length), out var number))
        {
            key.Add(number.IsNegative ? (byte)1 : (byte)2, number.Digits, number.Point);
            return;
        }
        key.Add(cell.IsBinary ? (byte)3 : (byte)4, to is { Family: TypeFamily.Text, IsPadded: true } ? value.TrimEnd((byte)' ') : value, 0);
    }

    private static Span<byte> Space(ref byte[] space, int length)
    {
        if (space.Length < length) space = new byte[length];
        return space;
    }

    private (CsvProblem, bool) Number(ReadOnlySpan<byte> value)
    {
        if (!NumberText.TryRead(value, Space(ref _digits, value.Length), out var number))
        {
            // A source of the same type already has them, and the other types have nothing like them.
            var isSpecial = from.IsNumber && value.ContainsAny("nN"u8);
            return (isSpecial && (to.Family == from.Family || (from.Family == TypeFamily.Real && to is { Family: TypeFamily.Decimal, Digits: ColumnType.NoLimit })) ? CsvProblem.None
                : isSpecial ? CsvProblem.OutOfRange : CsvProblem.NotANumber, false);
        }
        if (to.Family == TypeFamily.Real) return Real(value, number);
        var scale = to.Family == TypeFamily.Integer ? 0 : to.Scale;
        var isRounded = number.Decimals > scale;
        if (isRounded && to.RefusesDecimals) return (CsvProblem.NotAnInteger, false);
        // Rounding can take a number out of the limits: 127.6, or 9.99 with one decimal.
        var fits = to.Family == TypeFamily.Integer
            ? number.ToInteger() is { } whole && whole + (isRounded && number.RoundsUp(0) ? number.IsNegative ? -1 : 1 : 0) is var rounded && rounded >= to.Min && rounded <= to.Max
            : to.Digits == ColumnType.NoLimit || number.Whole + (isRounded && number.GrowsWith(scale) ? 1 : 0) <= to.Digits - to.Scale;
        if (to.Family == TypeFamily.Decimal && to.Min == 0 && number.IsNegative) fits = false;
        return (fits ? CsvProblem.None : CsvProblem.OutOfRange, fits && isRounded);
    }

    private (CsvProblem, bool) Real(ReadOnlySpan<byte> value, NumberText number)
    {
        if (!double.TryParse(value.Trim((byte)' '), NumberStyles.Float, CultureInfo.InvariantCulture, out var real)) return (CsvProblem.NotANumber, false);
        if (!double.IsFinite(to.IsSingle ? (float)real : real)) return (CsvProblem.OutOfRange, false);
        // All the numbers with these digits come back as they were.
        if (number.Digits.Length <= (to.IsSingle ? 6 : 15) && number.Point is > -30 and < 38) return default;
        return (CsvProblem.None, !IsKept(number, real, to.IsSingle));
    }

    private bool IsKept(NumberText number, double real, bool isSingle)
    {
        Span<byte> shown = stackalloc byte[32];
        int length;
        var isWritten = isSingle ? ((float)real).TryFormat(shown, out length, "R", CultureInfo.InvariantCulture) : real.TryFormat(shown, out length, "R", CultureInfo.InvariantCulture);
        return isWritten && NumberText.TryRead(shown[..length], _other, out var kept) && kept.Equals(number);
    }

    /// <summary>In SQLite a text that looks like a number is kept as one, and its numbers have 8 bytes.</summary>
    private bool ChangesInAny(ReadOnlySpan<byte> value)
    {
        if (!NumberText.TryRead(value, Space(ref _digits, value.Length), out var number)) return false;
        var isWhole = long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole);
        if (isWhole && to.Family == TypeFamily.AnyReal) return !IsKept(number, whole, false);
        // What was already a number is not written in another way.
        if (from.Family is not (TypeFamily.Text or TypeFamily.Any)) return false;
        Span<byte> shown = stackalloc byte[32];
        int length;
        if (isWhole) return !(whole.TryFormat(shown, out length, default, CultureInfo.InvariantCulture) && value.SequenceEqual(shown[..length]));
        var real = double.Parse(value.Trim((byte)' '), NumberStyles.Float, CultureInfo.InvariantCulture);
        return !(real.TryFormat(shown, out length, "R", CultureInfo.InvariantCulture) && value.SequenceEqual(shown[..length]));
    }

    private (CsvProblem, bool) Text(ReadOnlySpan<byte> value)
    {
        // Each character has one byte or more.
        if (value.Length > to.Length && new CellValue(value.ToArray()).CountCharacters() > to.Length) return (CsvProblem.TooLong, false);
        if (value.Length > to.MaxBytes) return (CsvProblem.TooLong, false);
        if (!FitsEncoding(value, to.Encoding)) return (CsvProblem.NotInEncoding, false);
        return (CsvProblem.None, to.IsPadded && !from.IsPadded && value.EndsWith(" "u8));
    }

    private const string Windows = "€‚ƒ„…†‡ˆ‰Š‹ŒŽ‘’“”•–—˜™š›œžŸ";

    /// <summary>The encodings that <see cref="FitsEncoding"/> knows. Of any other one, it says that all fits.</summary>
    public static bool KnowsEncoding(string encoding) => encoding is "" or "ascii" or "utf8mb3" or "iso-8859-1" or "windows-1252";

    private static bool FitsEncoding(ReadOnlySpan<byte> value, string encoding)
    {
        if (encoding.Length == 0 || !value.ContainsAnyExceptInRange((byte)0, (byte)127)) return true;
        switch (encoding)
        {
            case "ascii": return false;
            case "utf8mb3": return !value.ContainsAnyInRange((byte)0xF0, (byte)0xFF);
            case "iso-8859-1" or "windows-1252":
                while (!value.IsEmpty)
                {
                    Rune.DecodeFromUtf8(value, out var rune, out var length);
                    var fits = rune.Value < 0x80 || (rune.Value is >= 0xA0 and <= 0xFF) || (encoding == "iso-8859-1" ? rune.Value <= 0xFF : rune.IsBmp && Windows.Contains((char)rune.Value));
                    if (!fits) return false;
                    value = value[length..];
                }
                return true;
            default: return true;
        }
    }

    private (CsvProblem, bool) Clock(ReadOnlySpan<byte> value)
    {
        if (from.Family == TypeFamily.Text)
        {
            var text = Encoding.UTF8.GetString(value).Trim();
            if (to.Family == TypeFamily.Time ? !TimeOnly.TryParse(text, CultureInfo.InvariantCulture, out _) : CsvValues.Date(text, DateOrder.YearFirst) == null) return (CsvProblem.NotADate, false);
        }
        // 0000-00-00 and also 2026-00-00.
        if (to.RefusesZeroDates && value.Length >= 10 && (value.StartsWith("0000"u8) || value[5..7].SequenceEqual("00"u8) || value[8..10].SequenceEqual("00"u8))) return (CsvProblem.NotADate, false);
        var space = value.IndexOfAny(" T"u8);
        var clock = to.Family == TypeFamily.Time ? value : space < 0 ? default : value[space..];
        if (to.Family == TypeFamily.Date) return (CsvProblem.None, WithoutZone(clock).ContainsAnyInRange((byte)'1', (byte)'9'));
        if (to.Moments is { } moments)
        {
            Span<byte> limit = stackalloc byte[32];
            var start = value[..Math.Min(value.Length, 19)];
            if (start.SequenceCompareTo(limit[..Encoding.ASCII.GetBytes(moments.First, limit)]) < 0 || start.SequenceCompareTo(limit[..Encoding.ASCII.GetBytes(moments.Last, limit)]) > 0)
                return (CsvProblem.OutOfRange, false);
        }
        clock = WithoutZone(clock);
        var point = clock.IndexOf((byte)'.');
        return (CsvProblem.None, point >= 0 && clock[(point + 1)..].TrimEnd((byte)'0').Length > to.Fraction);
    }

    /// <summary>After the time there can be a zone, like +02, or BC.</summary>
    private static ReadOnlySpan<byte> WithoutZone(ReadOnlySpan<byte> clock)
    {
        var end = clock.Length > 1 ? clock[1..].IndexOfAny("+-ZB"u8) : -1;
        return end < 0 ? clock : clock[..(end + 1)];
    }

    private bool IsChoice(ReadOnlySpan<byte> value)
    {
        foreach (var choice in _choices)
        {
            if (value.SequenceEqual(choice)) return true;
        }
        return false;
    }

    private static bool IsBoolean(ReadOnlySpan<byte> value)
    {
        foreach (var word in (ReadOnlySpan<string>)["t", "f", "true", "false", "yes", "no", "on", "off", "1", "0", "y", "n"])
        {
            if (Ascii.EqualsIgnoreCase(value.Trim((byte)' '), word)) return true;
        }
        return false;
    }
}
