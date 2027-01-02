using System.Globalization;
using System.Numerics;

namespace KinSQL.Core.Sql;

public enum ParameterType { Text, Integer, Decimal, Date, DateTime, Boolean }

/// <summary>Why a value cannot be sent as it is written.</summary>
public enum ValueProblem
{
    /// <summary>It is not written like a value of its type.</summary>
    WrongFormat,
    /// <summary>It would lose digits.</summary>
    TooManyDigits,
}

/// <summary>The value of a parameter, as the user wrote it.</summary>
/// <param name="Text">Null is NULL, which is not the same as an empty text.</param>
/// <param name="IsSecret">It is never shown.</param>
public sealed record ParameterValue(string Name, ParameterType Type, string? Text, bool IsSecret = false)
{
    // Nobody writes a number longer than this, and making it would take a long time.
    private const int MostDigits = 1000;

    private static readonly string[] Dates = ["yyyy-MM-dd"];
    private static readonly string[] Times =
    [
        "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.FFFFFF", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFF",
    ];

    /// <summary>
    /// What the driver gets: a string, a long, a <see cref="BigInteger"/>, a decimal, a <see cref="DateOnly"/>, a
    /// <see cref="System.DateTime"/> or a bool. It is null for NULL.
    /// </summary>
    /// <exception cref="FormatException">There is a <see cref="Problem"/>.</exception>
    public object? Value => Text == null ? null : Read(out var value) is { } problem ? throw new FormatException($"The value of :{Name} is not valid: {problem}") : value;

    public ValueProblem? Problem => Text == null ? null : Read(out _);

    private ValueProblem? Read(out object? value)
    {
        value = null;
        var text = Text!;
        if (Type == ParameterType.Text)
        {
            value = text;
            return null;
        }
        text = text.Trim();
        switch (Type)
        {
            case ParameterType.Integer:
                if (!IsNumber(text, false)) return ValueProblem.WrongFormat;
                if (text.Length > MostDigits) return ValueProblem.TooManyDigits;
                var number = BigInteger.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                value = number >= long.MinValue && number <= long.MaxValue ? (object)(long)number : number;
                return null;
            case ParameterType.Decimal:
                if (!IsNumber(text, true)) return ValueProblem.WrongFormat;
                // It rounds what does not fit, and says nothing.
                if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var exact) || Digits(exact.ToString(CultureInfo.InvariantCulture)) != Digits(text))
                    return ValueProblem.TooManyDigits;
                value = exact;
                return null;
            case ParameterType.Date:
                if (!DateOnly.TryParseExact(text, Dates, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return ValueProblem.WrongFormat;
                value = date;
                return null;
            case ParameterType.DateTime:
                if (!DateTime.TryParseExact(text, Times, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return ValueProblem.WrongFormat;
                value = time;
                return null;
            default:
                if (!bool.TryParse(text, out var isTrue)) return ValueProblem.WrongFormat;
                value = isTrue;
                return null;
        }
    }

    private static bool IsNumber(string text, bool hasPoint)
    {
        var digits = text.AsSpan(text.StartsWith('-') || text.StartsWith('+') ? 1 : 0);
        var point = hasPoint ? digits.IndexOf('.') : -1;
        var whole = point < 0 ? digits : digits[..point];
        var rest = point < 0 ? default : digits[(point + 1)..];
        return whole.Length > 0 && !whole.ContainsAnyExceptInRange('0', '9') && !rest.ContainsAnyExceptInRange('0', '9') && (point < 0 || rest.Length > 0);
    }

    /// <summary>The number without what does not change it: the sign and the zeros before it. The ones at the end say how exact it is.</summary>
    private static string Digits(string text)
    {
        var digits = text.TrimStart('-', '+').TrimStart('0');
        return digits.Length == 0 || digits[0] == '.' ? "0" + digits : digits;
    }

    /// <summary>A value could end up in a log or in a report, so it is never here.</summary>
    public override string ToString() => $":{Name} ({Type})";
}
