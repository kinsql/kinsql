using System.Globalization;

namespace KinSQL.Core.Transfer;

public enum TypeFamily
{
    /// <summary>A type that is only compared by its name, like uuid or json.</summary>
    Other,
    Boolean, Integer, Decimal, Real, Text, Bytes, Date, Moment, Time, Choice, Choices,
    /// <summary>A column of SQLite that takes any value, and keeps as a number what looks like one.</summary>
    AnyNumber,
    /// <summary>The same, and its numbers are of 8 bytes with decimals.</summary>
    AnyReal,
    /// <summary>A column of SQLite that takes any value as it comes.</summary>
    Any,
}

/// <summary>
/// What a column admits, as its type says it. A number that is not known, because a result does not have it, is the one of a type without limit: of
/// a source, it is what could come.
/// </summary>
/// <param name="Name">The type as the server writes it, to compare the ones of <see cref="TypeFamily.Other"/>.</param>
public sealed record ColumnType(TypeFamily Family, string Name)
{
    public const int NoLimit = 1_000_000;

    /// <summary>The smallest and the greatest number, if they are not given by the digits.</summary>
    public decimal? Min { get; init; }
    public decimal? Max { get; init; }

    /// <summary>All the digits of a decimal, and how many of them are after the point.</summary>
    public int Digits { get; init; } = NoLimit;
    public int Scale { get; init; } = NoLimit;

    /// <summary>Characters of a text, or bytes.</summary>
    public long Length { get; init; } = long.MaxValue;

    /// <summary>A limit in bytes for a text, besides the one of its characters.</summary>
    public long MaxBytes { get; init; } = long.MaxValue;

    /// <summary>It always has the same length, so the spaces or the zeros at the end are not kept as they came.</summary>
    public bool IsPadded { get; init; }

    /// <summary>A number of 4 bytes.</summary>
    public bool IsSingle { get; init; }

    /// <summary>The server shows fewer digits than it has.</summary>
    public bool IsShownShort { get; init; }

    /// <summary>It is a point in time, and not what a clock of some place showed.</summary>
    public bool HasZone { get; init; }

    /// <summary>Digits after the second.</summary>
    public int Fraction { get; init; } = 6;

    /// <summary>The first and the last moment, if they are fewer than the ones that a date can have.</summary>
    public (string First, string Last)? Moments { get; init; }

    /// <summary>It does not admit 0000-00-00, which others of the same type do.</summary>
    public bool RefusesZeroDates { get; init; }

    /// <summary>The encoding of a text, as the server calls it. It is empty if any character fits.</summary>
    public string Encoding { get; init; } = "";

    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>It is always the same type, also in another server. If not, somebody made it, and the other one can be different.</summary>
    public bool IsOfTheServer { get; init; } = true;

    /// <summary>Whether it fails instead of rounding.</summary>
    public bool RefusesDecimals { get; init; }

    public bool IsAny => Family is TypeFamily.Any or TypeFamily.AnyNumber or TypeFamily.AnyReal;
    public bool IsNumber => Family is TypeFamily.Integer or TypeFamily.Decimal or TypeFamily.Real;
    public bool IsClock => Family is TypeFamily.Date or TypeFamily.Moment or TypeFamily.Time;

    /// <summary>Separates varchar(20) in its name and its numbers. What is after them, like unsigned or without time zone, stays in the name.</summary>
    public static (string Name, int[] Numbers) Split(string type)
    {
        var lower = type.Trim().ToLowerInvariant();
        var (open, close) = (lower.IndexOf('('), lower.IndexOf(')'));
        if (open < 0 || close < open) return (lower, []);
        var numbers = new List<int>();
        foreach (var part in lower[(open + 1)..close].Split(','))
        {
            if (!int.TryParse(part.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)) return (lower, []);
            numbers.Add(number);
        }
        return ($"{lower[..open].TrimEnd()} {lower[(close + 1)..].TrimStart()}".Trim(), [.. numbers]);
    }
}

/// <summary>Why a value could not arrive as it was.</summary>
public enum FitReason
{
    /// <summary>A NULL, and the column needs a value.</summary>
    Nulls,
    /// <summary>It can be too large.</summary>
    Range,
    Length,
    Encoding,
    /// <summary>Not one of the values of the column.</summary>
    Choice,
    /// <summary>The text may not be what the column expects.</summary>
    Format,
    ZeroDates,
    /// <summary>Only the server knows what it does with them.</summary>
    Unknown,

    // From here on the server changes the value without saying it.

    /// <summary>It is rounded.</summary>
    Decimals,
    /// <summary>The last digits of a number of 4 or 8 bytes.</summary>
    Precision,
    /// <summary>The time of a date.</summary>
    Time,
    /// <summary>What is smaller than a second.</summary>
    Fraction,
    /// <summary>From a moment to the clock of some place, or the other way.</summary>
    Zone,
    /// <summary>The spaces or the zeros at the end.</summary>
    Padding,
    /// <summary>It is read and written again in another way, like 007 that ends as 7.</summary>
    Writing,
    /// <summary>A type that is converted to another one, and only the server knows how.</summary>
    Conversion,
}

public enum FitKind
{
    Exact,
    /// <summary>Some values can be refused. Nothing changes without an error.</summary>
    MayFail,
    /// <summary>Some values can change, and the server does not say it.</summary>
    Loses,
    /// <summary>It makes no sense, or the server never admits it.</summary>
    Impossible,
}

/// <summary>Whether the values of a column fit in another one, by their types.</summary>
/// <param name="Reasons">The ones that only make it fail go first.</param>
public sealed record ColumnFit(FitKind Kind, IReadOnlyList<FitReason> Reasons)
{
    /// <summary>KinSQL can say of each value whether it fits.</summary>
    public bool CanCheck => !Reasons.Any(reason => reason is FitReason.Unknown or FitReason.Conversion);

    /// <param name="mayBeNull">In the source.</param>
    /// <param name="needsValue">In the destination.</param>
    public static ColumnFit Of(ColumnType from, ColumnType to, bool mayBeNull = false, bool needsValue = false)
    {
        var reasons = new SortedSet<FitReason>();
        if (!Compare(from, to, reasons)) return new(FitKind.Impossible, []);
        if (mayBeNull && needsValue) reasons.Add(FitReason.Nulls);
        return new(reasons.Count == 0 ? FitKind.Exact : reasons.Max >= FitReason.Decimals ? FitKind.Loses : FitKind.MayFail, [.. reasons]);
    }

    private static bool Compare(ColumnType from, ColumnType to, SortedSet<FitReason> reasons)
    {
        if (to.IsAny || from.IsAny) return CompareAny(from, to, reasons);
        // Of a type with names for its values, what matters is that the name is there.
        if (to is { Family: TypeFamily.Other, Choices.Count: > 0 } && from.Family is TypeFamily.Other or TypeFamily.Text)
        {
            reasons.Add(FitReason.Choice);
            return true;
        }
        // What is shown is not all that there is.
        if (from.IsShownShort) reasons.Add(FitReason.Precision);
        switch (to.Family)
        {
            case TypeFamily.Text:
                if (from.Family == TypeFamily.Bytes) return false;
                if (Longest(from) > to.Length || (from.Family == TypeFamily.Text && Math.Min(from.MaxBytes, from.Length == long.MaxValue ? long.MaxValue : from.Length * 4) > to.MaxBytes)) reasons.Add(FitReason.Length);
                if (to.Encoding.Length > 0 && from.Family is TypeFamily.Text or TypeFamily.Other or TypeFamily.Choice or TypeFamily.Choices)
                {
                    reasons.Add(FitReason.Encoding);
                    if (!ValueCheck.KnowsEncoding(to.Encoding)) reasons.Add(FitReason.Unknown);
                }
                if (to.IsPadded && from is { Family: TypeFamily.Text, IsPadded: false }) reasons.Add(FitReason.Padding);
                return true;
            case TypeFamily.Bytes:
                if (from.Family != TypeFamily.Bytes) return false;
                if (from.Length > to.Length) reasons.Add(FitReason.Length);
                if (to.IsPadded && !(from.IsPadded && from.Length == to.Length)) reasons.Add(FitReason.Padding);
                return true;
            case TypeFamily.Integer or TypeFamily.Decimal or TypeFamily.Real when from.IsNumber:
                CompareNumbers(from, to, reasons);
                return true;
            case TypeFamily.Date or TypeFamily.Moment or TypeFamily.Time when from.IsClock:
                return CompareClocks(from, to, reasons);
            case TypeFamily.Choice or TypeFamily.Choices when from.Family is TypeFamily.Choice or TypeFamily.Choices or TypeFamily.Text:
                if (from.Family == TypeFamily.Text || from.Choices.Count == 0 || from.Choices.Except(to.Choices).Any() || (from.Family == TypeFamily.Choices && to.Family == TypeFamily.Choice)) reasons.Add(FitReason.Choice);
                return true;
            case TypeFamily.Boolean when from.Family == TypeFamily.Boolean:
                return true;
            case TypeFamily.Other when from.Family == TypeFamily.Other:
                if (from.Name != to.Name) reasons.Add(FitReason.Conversion);
                else if (!to.IsOfTheServer) reasons.Add(FitReason.Unknown);
                return true;
        }
        if (from.Family == TypeFamily.Text)
        {
            // A text is never longer or shorter for a number: it is read.
            reasons.Add(to.Family == TypeFamily.Other ? FitReason.Conversion : FitReason.Format);
            reasons.Add(FitReason.Writing);
            return true;
        }
        if (from.Family == TypeFamily.Other || to.Family == TypeFamily.Other)
        {
            reasons.Add(FitReason.Conversion);
            return true;
        }
        return false;
    }

    /// <summary>The columns of SQLite do not limit what they have, so what matters is what each one does with what it gets.</summary>
    private static bool CompareAny(ColumnType from, ColumnType to, SortedSet<FitReason> reasons)
    {
        switch (to.Family)
        {
            case TypeFamily.Any or TypeFamily.Text:
                break;
            case TypeFamily.AnyNumber or TypeFamily.AnyReal:
                // A text that looks like a number ends as one.
                if (from.Family is TypeFamily.Text or TypeFamily.Any) reasons.Add(FitReason.Writing);
                if (to.Family == TypeFamily.AnyReal && from.Family is not (TypeFamily.AnyReal or TypeFamily.Real)) reasons.Add(FitReason.Precision);
                break;
            default:
                // The table is STRICT, and the source is not.
                reasons.Add(FitReason.Format);
                break;
        }
        return true;
    }

    private static long Longest(ColumnType type) => type.Family switch
    {
        TypeFamily.Integer => Math.Max(Written(type.Min), Written(type.Max)),
        // A sign, a point and the zero before it.
        TypeFamily.Decimal => type.Digits == ColumnType.NoLimit ? long.MaxValue : type.Digits + 3L,
        TypeFamily.Real => 25,
        TypeFamily.Date => 13,
        TypeFamily.Moment or TypeFamily.Time => 36,
        TypeFamily.Boolean => 1,
        TypeFamily.Choice when type.Choices.Count > 0 => type.Choices.Max(choice => choice.Length),
        TypeFamily.Choices when type.Choices.Count > 0 => type.Choices.Sum(choice => choice.Length + 1L),
        TypeFamily.Other when type.Name == "uuid" => 36,
        TypeFamily.Text => type.Length,
        _ => long.MaxValue,
    };

    private static int Written(decimal? number) => number is { } known ? known.ToString(CultureInfo.InvariantCulture).Length : ColumnType.NoLimit;

    private static void CompareNumbers(ColumnType from, ColumnType to, SortedSet<FitReason> reasons)
    {
        if (to.Family == TypeFamily.Real)
        {
            var kept = to.IsSingle ? 6 : 15;
            var isExact = from.Family switch
            {
                TypeFamily.Real => from.IsSingle || !to.IsSingle,
                TypeFamily.Integer => Math.Max(Math.Abs(from.Min ?? decimal.MaxValue), Math.Abs(from.Max ?? decimal.MaxValue)) <= (to.IsSingle ? 1 << 24 : 1L << 53),
                _ => from.Digits <= kept,
            };
            if (!isExact) reasons.Add(FitReason.Precision);
            if (to.IsSingle && from.Family != TypeFamily.Integer && !(from.Family == TypeFamily.Decimal && from.Digits - from.Scale <= 38) && !from.IsSingle) reasons.Add(FitReason.Range);
            return;
        }
        var scale = to.Family == TypeFamily.Integer ? 0 : to.Scale;
        if (from.Family == TypeFamily.Real ? scale < ColumnType.NoLimit : from.Family == TypeFamily.Decimal && from.Scale > scale) reasons.Add(FitReason.Decimals);
        if (!FitsRange(from, to)) reasons.Add(FitReason.Range);
    }

    private static bool FitsRange(ColumnType from, ColumnType to)
    {
        if (to is { Family: TypeFamily.Decimal, Digits: ColumnType.NoLimit, Min: null }) return true;
        if (from.Family == TypeFamily.Real) return false;
        if (from.Family == TypeFamily.Integer && to.Family == TypeFamily.Integer) return from.Min >= to.Min && from.Max <= to.Max;
        if (to.Min == 0 && !(from.Min >= 0)) return false;
        // With as many digits as the destination, or fewer, before the point.
        var whole = from.Family == TypeFamily.Integer ? Math.Max(Digits(from.Min), Digits(from.Max)) : from.Digits - from.Scale;
        if (from.Digits == ColumnType.NoLimit && from.Family == TypeFamily.Decimal) return false;
        // Of an integer, one digit less than its greatest number has is always inside.
        return whole <= (to.Family == TypeFamily.Integer ? Math.Min(Digits(to.Min == 0 ? to.Max : to.Min), Digits(to.Max)) - 1 : to.Digits == ColumnType.NoLimit ? ColumnType.NoLimit : to.Digits - to.Scale);

        static int Digits(decimal? number) => number is { } known ? Math.Abs(known).ToString(CultureInfo.InvariantCulture).Length : ColumnType.NoLimit;
    }

    private static bool CompareClocks(ColumnType from, ColumnType to, SortedSet<FitReason> reasons)
    {
        if (from.Family == TypeFamily.Time != (to.Family == TypeFamily.Time)) return false;
        if (to.RefusesZeroDates) reasons.Add(FitReason.ZeroDates);
        if (to.Family == TypeFamily.Date)
        {
            if (from.Family == TypeFamily.Moment) reasons.Add(FitReason.Time);
            return true;
        }
        if (from.Family != TypeFamily.Date && from.Fraction > to.Fraction) reasons.Add(FitReason.Fraction);
        if (from.HasZone != to.HasZone) reasons.Add(FitReason.Zone);
        if (to.Moments is { } last && !(from.Moments is { } known && string.CompareOrdinal(known.Last, last.Last) <= 0)) reasons.Add(FitReason.Range);
        return true;
    }
}
