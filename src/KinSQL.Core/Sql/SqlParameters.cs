using System.Text;

namespace KinSQL.Core.Sql;

/// <summary>Where a parameter is in a text, with its two dots.</summary>
/// <param name="IsCount">It says how many rows, like in LIMIT :n, so it can only be a whole number.</param>
public readonly record struct ParameterMark(int Start, int Length, bool IsCount = false)
{
    public int End => Start + Length;
    public string Name(string sql) => sql.Substring(Start + 1, Length - 1);
}

/// <summary>
/// Finds the parameters of a statement, that are written like :name in all the databases. Two dots already mean other
/// things (a::text, @a := 1, a[1:n], json_object(key: value), and the labels of a routine), so a name after them is only a
/// parameter where there can only be a value. If there is any doubt it is not one, and the text is sent as it is.
/// </summary>
public static class SqlParameters
{
    // A value can follow these words. After any other one, like the name of a column, two dots are something else.
    private static readonly HashSet<string> BeforeValue = new(StringComparer.OrdinalIgnoreCase)
    {
        "select", "distinct", "all", "any", "some", "where", "and", "or", "not", "xor", "in", "is", "between", "like", "ilike", "rlike", "regexp", "glob", "match", "to", "escape", "div", "mod", "binary",
        "case", "when", "then", "else", "on", "having", "by", "limit", "offset", "fetch", "first", "next", "value", "values", "set", "returning", "using", "interval", "call", "return", "as", "default",
        "for", "zone", "rows", "separator", "both", "leading", "trailing", "kill",
        // There can only be a name, and then the server says it.
        "from", "join", "into", "update", "table",
    };

    // The ones that cannot be the name of a column, for the keys of a JSON object.
    private static readonly HashSet<string> NeverNames = new(StringComparer.OrdinalIgnoreCase) { "and", "or", "not", "in", "like", "case", "when", "then", "else", "select", "distinct" };

    private static readonly HashSet<string> Routines = new(StringComparer.OrdinalIgnoreCase) { "procedure", "function", "trigger", "event", "package" };
    private static readonly HashSet<string> Objects = new(StringComparer.OrdinalIgnoreCase) { "table", "view", "index", "database", "schema", "type" };

    private enum Place { Parentheses, JsonObject, Array, Subscript }

    /// <param name="sql">One statement.</param>
    public static IReadOnlyList<ParameterMark> Find(string sql, SqlSyntax syntax)
    {
        // Almost no text has them, and a long one is only read if it can.
        if (!sql.Contains(':')) return [];
        var marks = new List<ParameterMark>();
        var places = new Stack<Place>();
        var scanner = new SqlScanner(sql, syntax);
        var words = 0;
        var creates = false;
        var canFollow = false;  // A value can be written here.
        var wasName = false;    // The word before is after a point or two dots, so it does not mean what it says.
        var before = "";
        while (scanner.Next())
        {
            var kind = scanner.Kind;
            if (kind is TokenKind.Space or TokenKind.Comment) continue;
            var text = scanner.Text;
            if (kind == TokenKind.Word)
            {
                var word = text.ToString();
                if (++words == 1) creates = Is(word, "create") || Is(word, "alter");
                // The body of a routine has labels, and its text is not for now.
                if (words == 2 && !creates && Is(before, "begin") && Is(word, "not")) return [];
                if (creates && Objects.Contains(word)) creates = false;
                if (creates && words <= 12 && Routines.Contains(word)) return [];
                var isName = wasName;
                var endsValue = !canFollow;
                wasName = false;
                canFollow = !isName && BeforeValue.Contains(word);
                // In json_object(value: 1) it is a name, and in json_object('a' value 1) it is not.
                if (canFollow && IsIn(Place.JsonObject) && !NeverNames.Contains(word)) canFollow = Is(word, "value") && endsValue;
                before = isName ? "" : word;
                continue;
            }
            if (kind == TokenKind.Symbol && text[0] == ':' && IsMark(sql, scanner.Start, syntax, out var end) && canFollow && !IsIn(Place.Subscript))
            {
                marks.Add(new(scanner.Start, end - scanner.Start, Is(before, "limit") || Is(before, "offset") || Is(before, "first") || Is(before, "next") || Is(before, "rows")));
                scanner.End = end;
                canFollow = wasName = false;
                before = "";
                continue;
            }
            wasName = false;
            if (kind == TokenKind.Symbol)
            {
                switch (text[0])
                {
                    case '(':
                        places.Push(Is(before, "json_object") || Is(before, "json_objectagg") ? Place.JsonObject : Place.Parentheses);
                        break;
                    case '[':
                        places.Push(Is(before, "array") || (canFollow && IsIn(Place.Array)) ? Place.Array : Place.Subscript);
                        break;
                    case ')' or ']':
                        places.TryPop(out _);
                        break;
                    case '.' or ':':
                        wasName = true;
                        break;
                }
                canFollow = text[0] is not (')' or ']' or '.');
            }
            else canFollow = false;
            before = "";
        }
        return marks;

        bool IsIn(Place place) => places.TryPeek(out var last) && last == place;
    }

    /// <summary>Two dots right before a word, and not the ones of ::type, := or a:b:c.</summary>
    private static bool IsMark(string sql, int at, SqlSyntax syntax, out int end)
    {
        end = at;
        if (at > 0 && sql[at - 1] == ':') return false;
        var scanner = new SqlScanner(sql, syntax) { End = at + 1 };
        if (!scanner.Next() || scanner.Kind != TokenKind.Word) return false;
        end = scanner.End;
        return !(end < sql.Length && sql[end] == ':' && !(end + 1 < sql.Length && sql[end + 1] == ':'));
    }

    /// <summary>The names, each one once, in the order in which they are written. :a and :A are two.</summary>
    public static IReadOnlyList<string> Names(string sql, IReadOnlyList<ParameterMark> marks)
    {
        var names = new List<string>();
        foreach (var mark in marks)
        {
            var name = mark.Name(sql);
            if (!names.Contains(name)) names.Add(name);
        }
        return names;
    }

    /// <summary>
    /// The same text, with the same length, where each parameter is a number. It is for what looks at the words of a
    /// statement: a parameter that is called :where would look like a WHERE.
    /// </summary>
    public static string Mask(string sql, IReadOnlyList<ParameterMark> marks) => marks.Count == 0 ? sql : string.Create(sql.Length, (sql, marks), static (result, of) =>
    {
        of.sql.CopyTo(result);
        foreach (var mark in of.marks)
        {
            var place = result.Slice(mark.Start, mark.Length);
            place.Fill(' ');
            place[1] = '0';
        }
    });

    /// <summary>The same text, with something else in the place of each parameter.</summary>
    /// <param name="write">Gets the number of the mark.</param>
    public static string Replace(string sql, IReadOnlyList<ParameterMark> marks, Func<int, string> write)
    {
        if (marks.Count == 0) return sql;
        var result = new StringBuilder(sql.Length + (marks.Count * 8));
        var copied = 0;
        for (var i = 0; i < marks.Count; i++)
        {
            result.Append(sql, copied, marks[i].Start - copied).Append(write(i));
            copied = marks[i].End;
        }
        return result.Append(sql, copied, sql.Length - copied).ToString();
    }

    /// <summary>
    /// A mark that the database itself has for values, like ? or $1, or null. Together with the ones of KinSQL, it would
    /// take the value of one of them in silence.
    /// </summary>
    public static string? OtherMark(string sql, SqlSyntax syntax)
    {
        var scanner = new SqlScanner(sql, syntax);
        while (scanner.Next())
        {
            if (scanner.Kind != TokenKind.Symbol || scanner.Text[0] != syntax.ValueMark) continue;
            if (syntax.ValueMark == '?') return "?";
            var start = scanner.Start;
            if (scanner.Next() && scanner.Kind == TokenKind.Number && scanner.Start == start + 1) return sql[start..scanner.End];
            scanner.End = start + 1;
        }
        return null;
    }

    private static bool Is(string word, string other) => word.Equals(other, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A statement with the values of its parameters. Only these values go to the driver, and never inside the text.</summary>
public sealed class SqlQuery
{
    private readonly IReadOnlyList<ParameterValue> _values;

    private SqlQuery(string sql, IReadOnlyList<ParameterMark> marks, IReadOnlyList<ParameterValue> values)
    {
        Sql = sql;
        Marks = marks;
        _values = values;
        Masked = SqlParameters.Mask(sql, marks);
    }

    public string Sql { get; }
    /// <summary>To look at what it does, without being confused by the names.</summary>
    public string Masked { get; }
    public IReadOnlyList<ParameterMark> Marks { get; }

    /// <param name="values">Null if there are no parameters here, and two dots are sent as they are.</param>
    /// <exception cref="ArgumentException">There is a parameter without a value.</exception>
    public static SqlQuery Read(string sql, SqlSyntax syntax, IReadOnlyList<ParameterValue>? values)
    {
        if (values == null) return new(sql, [], []);
        var marks = SqlParameters.Find(sql, syntax);
        var found = new ParameterValue[marks.Count];
        for (var i = 0; i < marks.Count; i++)
        {
            var name = marks[i].Name(sql);
            found[i] = values.FirstOrDefault(value => value.Name == name) ?? throw new ArgumentException($"There is no value for :{name}", nameof(values));
            _ = found[i].Value;
        }
        return new(sql, marks, found);
    }

    public ParameterValue ValueOf(int mark) => _values[mark];

    /// <summary>The same one after another text, like EXPLAIN.</summary>
    public SqlQuery After(string words) => new(words + Sql, [.. Marks.Select(mark => mark with { Start = mark.Start + words.Length })], _values);

    /// <summary>Whether it is written right after a word, like in LIMIT:n. What takes its place needs a space, or it would be the same word.</summary>
    public bool IsJoined(int mark) => Marks[mark].Start is > 0 and var start && (char.IsLetterOrDigit(Sql[start - 1]) || Sql[start - 1] is '_' or '$' or >= (char)0x80);

    /// <summary>The text with something else in the place of each parameter.</summary>
    public string Write(Func<int, string> write) => SqlParameters.Replace(Sql, Marks, write);
}
