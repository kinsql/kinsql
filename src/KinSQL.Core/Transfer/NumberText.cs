using System.Buffers;
using System.Globalization;

namespace KinSQL.Core.Transfer;

/// <summary>
/// A number that is written in any way, like 1.50, 15e-1 or +01.5: its digits without zeros at the ends, and where the point is. So any length is
/// compared exactly.
/// </summary>
internal ref struct NumberText
{
    private const int MaxDigits = 140_000;

    public bool IsNegative { get; private set; }
    public ReadOnlySpan<byte> Digits { get; private set; }

    /// <summary>How many digits there are before the point. It is zero or less for 0.05.</summary>
    public long Point { get; private set; }

    /// <summary>Digits before the point, and after it.</summary>
    public readonly long Whole => Math.Max(0, Point);
    public readonly long Decimals => Math.Max(0, Digits.Length - Point);
    public readonly bool IsZero => Digits.IsEmpty;

    /// <param name="space">Where the digits are left. It is enough if it is as long as the text.</param>
    /// <returns>False if it is not a number. NaN and Infinity are not.</returns>
    public static bool TryRead(ReadOnlySpan<byte> text, Span<byte> space, out NumberText number)
    {
        number = default;
        text = text.Trim(" \t\r\n"u8);
        if (text.Length > 0 && text[0] is (byte)'-' or (byte)'+')
        {
            number.IsNegative = text[0] == (byte)'-';
            text = text[1..];
        }
        var (length, hasPoint, hasDigit) = (0, false, false);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is >= (byte)'0' and <= (byte)'9')
            {
                hasDigit = true;
                if (length == 0 && c == (byte)'0')
                {
                    if (hasPoint) number.Point--;
                    continue;
                }
                if (length >= MaxDigits) return false;
                space[length++] = c;
                if (!hasPoint) number.Point++;
            }
            else if (c == (byte)'.' && !hasPoint) hasPoint = true;
            else if (c is (byte)'e' or (byte)'E' && hasDigit)
            {
                if (!int.TryParse(text[(i + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var power) || Math.Abs((long)power) > MaxDigits) return false;
                number.Point += power;
                break;
            }
            else return false;
        }
        if (!hasDigit) return false;
        while (length > 0 && space[length - 1] == (byte)'0') length--;
        number.Digits = space[..length];
        if (length == 0) (number.Point, number.IsNegative) = (0, false);
        return true;
    }

    public readonly bool Equals(NumberText other) => IsNegative == other.IsNegative && Point == other.Point && Digits.SequenceEqual(other.Digits);

    /// <summary>The part before the point, or null if it is greater than any integer of a database.</summary>
    public readonly decimal? ToInteger()
    {
        if (Point > 28) return null;
        var value = 0m;
        for (var i = 0; i < Point; i++) value = (value * 10) + (i < Digits.Length ? Digits[i] - '0' : 0);
        return IsNegative ? -value : value;
    }

    /// <summary>Whether leaving only these decimals goes to the next number.</summary>
    public readonly bool RoundsUp(int scale) => Point + scale is >= 0 and var kept && kept < Digits.Length && Digits[(int)kept] >= (byte)'5';

    /// <summary>The same, when that adds a digit before the point, like 9.99 that ends as 10.0.</summary>
    public readonly bool GrowsWith(int scale) => Point >= 0 && RoundsUp(scale) && !Digits[..(int)(Point + scale)].ContainsAnyExcept((byte)'9');
}
