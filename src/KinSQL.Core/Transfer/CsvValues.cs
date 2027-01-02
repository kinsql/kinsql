using System.Globalization;
using System.Text;
using KinSQL.Core.Connections;

namespace KinSQL.Core.Transfer;

public enum DateOrder { YearFirst, DayFirst, MonthFirst }

/// <summary>How a file writes its dates and its decimals.</summary>
public sealed record ValueStyle(DateOrder Dates = DateOrder.YearFirst, char Point = '.');

/// <summary>Why a column does not admit a value. The last three are only looked at in a transfer, where the values come from another table.</summary>
public enum CsvProblem { None, NotANumber, NotAnInteger, NotADate, TooLong, Missing, OtherCount, OutOfRange, NotInEncoding, NotAChoice }

/// <summary>Reads the values of a CSV as its columns need them, and says which ones they do not admit.</summary>
public static class CsvValues
{
    private enum Kind { Other, Integer, Number, Date, Time, Text }

    /// <summary>What the database has to receive for a value. If there is a problem, it is the value as it was.</summary>
    public static (string? Value, CsvProblem Problem) Read(string? value, TableColumn column, ValueStyle style, bool emptyIsNull = true)
    {
        value ??= emptyIsNull ? null : "";
        // The columns that get their number from the database accept nothing in some of them.
        if (value == null) return (null, column.IsNullable || column.IsAuto ? CsvProblem.None : CsvProblem.Missing);
        var (kind, length) = KindOf(column.Type);
        switch (kind)
        {
            case Kind.Integer or Kind.Number:
                if (Number(value.Trim(), style.Point) is not { } number) return (value, CsvProblem.NotANumber);
                // Some servers would round it without saying anything.
                return kind == Kind.Integer && number.Contains('.') && number[(number.IndexOf('.') + 1)..].Any(c => c != '0') ? (value, CsvProblem.NotAnInteger) : (number, CsvProblem.None);
            case Kind.Date or Kind.Time:
                return Date(value.Trim(), style.Dates) is { } date ? (date, CsvProblem.None) : (value, CsvProblem.NotADate);
            case Kind.Text when length > 0 && value.Length > length && value.EnumerateRunes().Count() > length:
                return (value, CsvProblem.TooLong);
            default:
                return (value, CsvProblem.None);
        }
    }

    private static (Kind Kind, int Length) KindOf(string type)
    {
        var lower = type.ToLowerInvariant();
        var open = lower.IndexOf('(');
        var name = (open < 0 ? lower : lower[..open]).Trim();
        var word = name.Split(' ')[0];
        // It is how MySQL keeps true and false.
        if (lower.StartsWith("tinyint(1)")) return (Kind.Other, 0);
        if (name.EndsWith("[]")) return (Kind.Other, 0);
        return word switch
        {
            "int" or "integer" or "bigint" or "smallint" or "tinyint" or "mediumint" => (Kind.Integer, 0),
            "numeric" or "decimal" or "dec" or "float" or "double" or "real" => (Kind.Number, 0),
            "date" => (Kind.Date, 0),
            "datetime" or "timestamp" => (Kind.Time, 0),
            "varchar" or "char" or "character" or "nvarchar" => (Kind.Text, open > 0 && int.TryParse(lower.AsSpan(open + 1).TrimEnd(')'), out var length) ? length : 0),
            _ => (Kind.Other, 0),
        };
    }

    /// <summary>
    /// With a point for the decimals, or null. The marks of the thousands are only accepted when there is no doubt
    /// of what they are, because 1,234 can be two different numbers.
    /// </summary>
    internal static string? Number(string text, char point)
    {
        if (text is "NaN" or "Infinity" or "-Infinity") return text;
        var other = point == '.' ? ',' : '.';
        var end = text.IndexOfAny(['e', 'E']);
        var (body, power) = end < 0 ? (text, "") : (text[..end], text[end..]);
        if (power.Length > 0 && !(power.Length > 1 && power[1..].TrimStart('+', '-') is { Length: > 0 } digits && digits.All(char.IsAsciiDigit) && power.Length - digits.Length <= 2)) return null;
        var sign = body.StartsWith('-') ? "-" : "";
        body = body.StartsWith('-') || body.StartsWith('+') ? body[1..] : body;
        var at = body.IndexOf(point);
        var (whole, rest) = at < 0 ? (body, "") : (body[..at], body[(at + 1)..]);
        if (whole.Contains(other))
        {
            var groups = whole.Split(other);
            if ((groups.Length == 2 && at < 0) || groups[0].Length is 0 or > 3 || groups.Skip(1).Any(group => group.Length != 3)) return null;
            whole = string.Concat(groups);
        }
        if (whole.Length + rest.Length == 0 || !whole.All(char.IsAsciiDigit) || !rest.All(char.IsAsciiDigit)) return null;
        return $"{sign}{(whole.Length == 0 ? "0" : whole)}{(rest.Length == 0 ? "" : ".")}{rest}{power}";
    }

    /// <summary>With the year first, or null. What is after the date is kept.</summary>
    internal static string? Date(string text, DateOrder order)
    {
        var end = text.IndexOfAny([' ', 'T']);
        var (day, time) = end < 0 ? (text, "") : (text[..end], text[(end + 1)..].Trim());
        if (Parts(day) is not { } parts) return null;
        var (y, m, d) = order switch { DateOrder.DayFirst => (parts[2], parts[1], parts[0]), DateOrder.MonthFirst => (parts[2], parts[0], parts[1]), _ => (parts[0], parts[1], parts[2]) };
        // The year is always written whole, so a date that starts with it is not mistaken for another.
        if (parts[0].Length == 4) (y, m, d) = (parts[0], parts[1], parts[2]);
        if (y.Length != 4 || m.Length > 2 || d.Length > 2) return null;
        var (year, month, number) = (int.Parse(y), int.Parse(m), int.Parse(d));
        if (year < 1 || month is < 1 or > 12 || number < 1 || number > DateTime.DaysInMonth(year, month)) return null;
        if (time.Length > 0 && !IsTime(time)) return null;
        return $"{year:0000}-{month:00}-{number:00}{(time.Length > 0 ? $" {time}" : "")}";
    }

    private static string[]? Parts(string day)
    {
        var parts = day.Split('/', '-', '.');
        return parts.Length == 3 && parts.All(part => part.Length is > 0 and <= 4 && part.All(char.IsAsciiDigit)) ? parts : null;
    }

    // Hours and minutes, with seconds and a zone or without them.
    private static bool IsTime(string text)
    {
        var zone = text.IndexOfAny(['+', '-', 'Z', ' ']);
        var clock = zone < 0 ? text : text[..zone];
        var parts = clock.Split(':');
        return parts.Length is 2 or 3 && int.TryParse(parts[0], NumberStyles.None, null, out var hour) && hour < 24 && int.TryParse(parts[1], NumberStyles.None, null, out var minute) && minute < 60
            && (parts.Length == 2 || (double.TryParse(parts[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var second) && second < 60));
    }

    /// <summary>
    /// The style that reads most of the values. A date like 03/04/2026 does not say its order, and then it is said that it is not sure.
    /// </summary>
    public static (ValueStyle Style, bool IsSure) Guess(IEnumerable<(string? Value, TableColumn Column)> values, DateOrder usual)
    {
        int day = 0, month = 0, both = 0, comma = 0, point = 0;
        foreach (var (value, column) in values)
        {
            if (value == null) continue;
            switch (KindOf(column.Type).Kind)
            {
                case Kind.Date or Kind.Time when Parts(value.Trim().Split(' ', 'T')[0]) is { } parts && parts[0].Length < 3:
                    var (isDay, isMonth) = (Date(value.Trim(), DateOrder.DayFirst) != null, Date(value.Trim(), DateOrder.MonthFirst) != null);
                    if (isDay && isMonth && parts[0].TrimStart('0') != parts[1].TrimStart('0')) both++;
                    else if (isDay && !isMonth) day++;
                    else if (isMonth && !isDay) month++;
                    break;
                case Kind.Integer or Kind.Number:
                    var (isPoint, isComma) = (Number(value.Trim(), '.') != null, Number(value.Trim(), ',') != null);
                    if (isPoint && !isComma) point++;
                    else if (isComma && !isPoint) comma++;
                    break;
            }
        }
        var order = day + month + both == 0 ? DateOrder.YearFirst : day == month ? (usual == DateOrder.YearFirst ? DateOrder.DayFirst : usual) : day > month ? DateOrder.DayFirst : DateOrder.MonthFirst;
        return (new(order, comma > point ? ',' : '.'), !(both > 0 && day == month));
    }
}

/// <summary>What was found in a column of a file.</summary>
/// <param name="Lines">The first lines that have a problem.</param>
/// <param name="Example">The first value that is not valid.</param>
public sealed record CsvColumnReport(long Right, long Wrong, CsvProblem Problem, IReadOnlyList<long> Lines, string Example);

/// <param name="Wrong">The rows that have some problem.</param>
/// <param name="OtherCount">The ones that have more or less values than the first one. They are also in the wrong ones.</param>
public sealed record CsvReport(long Rows, long Wrong, long OtherCount, IReadOnlyList<CsvColumnReport> Columns)
{
    private const int Shown = 3;

    /// <summary>Reads a whole file to say what the table would not admit. Nothing of it stays in memory.</summary>
    /// <param name="columns">Where each value goes, or null.</param>
    public static CsvReport Read(CsvReader reader, IReadOnlyList<TableColumn?> columns, bool hasHeader, ValueStyle style, bool emptyIsNull, Action<long> progress, CancellationToken cancel)
    {
        var values = new List<string?>();
        if (hasHeader) reader.Read(values);
        long rows = 0, wrong = 0, other = 0;
        var found = columns.Select(_ => (Right: 0L, Wrong: 0L, Problem: CsvProblem.None, Lines: new List<long>(), Example: "")).ToArray();
        while (reader.Read(values))
        {
            if (rows++ % 1024 == 0)
            {
                cancel.ThrowIfCancellationRequested();
                progress(rows);
            }
            if (values.Count != columns.Count)
            {
                (other, wrong) = (other + 1, wrong + 1);
                continue;
            }
            var isWrong = false;
            for (var i = 0; i < columns.Count; i++)
            {
                if (columns[i] is not { } column) continue;
                var problem = CsvValues.Read(values[i], column, style, emptyIsNull).Problem;
                if (problem == CsvProblem.None)
                {
                    found[i].Right++;
                    continue;
                }
                isWrong = true;
                if (found[i].Wrong++ == 0) (found[i].Problem, found[i].Example) = (problem, values[i] ?? "");
                if (found[i].Lines.Count < Shown) found[i].Lines.Add(reader.Line);
            }
            if (isWrong) wrong++;
        }
        return new(rows, wrong, other, [.. found.Select(column => new CsvColumnReport(column.Right, column.Wrong, column.Problem, column.Lines, column.Example))]);
    }

    /// <summary>Whether a row can be sent.</summary>
    public static CsvProblem Check(IReadOnlyList<string?> values, IReadOnlyList<TableColumn?> columns, ValueStyle style, bool emptyIsNull)
    {
        if (values.Count != columns.Count) return CsvProblem.OtherCount;
        for (var i = 0; i < columns.Count; i++)
        {
            if (columns[i] is { } column && CsvValues.Read(values[i], column, style, emptyIsNull).Problem is not CsvProblem.None and var problem) return problem;
        }
        return CsvProblem.None;
    }
}
