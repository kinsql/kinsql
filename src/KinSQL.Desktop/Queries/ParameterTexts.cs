using System.Globalization;
using System.Text;
using KinSQL.Core.Admin;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Queries;

/// <summary>How the values of the parameters are shown, and how the ones that are confidential are not.</summary>
internal static class ParameterTexts
{
    public const string Hidden = "•••";
    private const int Most = 200;

    /// <summary>
    /// The SQL with its values before it, as comments. They are first because a long text is cut, and a value has to be seen
    /// before it is accepted.
    /// </summary>
    public static string WithValues(string sql, IEnumerable<ParameterValue> values)
    {
        var text = new StringBuilder();
        foreach (var value in values.DistinctBy(value => value.Name)) text.Append("-- :").Append(value.Name).Append(" = ").Append(Describe(value)).Append('\n');
        return text.Length == 0 ? sql : text.Append('\n').Append(sql).ToString();
    }

    public static string Describe(ParameterValue value)
    {
        var type = Texts.Current.Name(value.Type);
        if (value.IsSecret) return $"{Hidden}  ({type}, {Texts.Current.ConfidentialValue})";
        if (value.Text is not { } text) return "NULL";
        if (value.Type != ParameterType.Text) return $"{text.Trim()}  ({type})";
        if (text.Length == 0) return $"''  ({Texts.Current.EmptyValue})";
        var shown = OnOneLine(text.Length > Most ? text[..Most] : text);
        return text.Length > Most ? $"'{shown}…  ({type}, {Texts.Current.Characters(text.Length)})" : $"'{shown}'  ({type})";
    }

    /// <summary>A value cannot look like the SQL that follows it: it stays in its line, and what is not seen is written.</summary>
    private static string OnOneLine(string text)
    {
        var line = new StringBuilder(text.Length);
        foreach (var c in text.ReplaceLineEndings("\n"))
        {
            if (c == '\n') line.Append('↵');
            else if (char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) line.Append($"\\u{(int)c:X4}");
            else line.Append(c);
        }
        return line.ToString();
    }

    /// <summary>What the server says, without the confidential values that it repeats.</summary>
    public static string Hide(string text, IReadOnlyList<ParameterValue>? values)
    {
        if (values == null || text.Length == 0) return text;
        var forms = values.Where(value => value.IsSecret).SelectMany(Forms).Distinct().OrderByDescending(form => form.Length).ToList();
        // First the ones that are complete: the start of one way of writing it can be inside another one.
        foreach (var form in forms) text = Hide(text, form, isCut: false);
        foreach (var form in forms) text = Hide(text, form, isCut: true);
        return text;
    }

    public static QueryPlan Hide(QueryPlan plan, IReadOnlyList<ParameterValue>? values)
    {
        if (values?.Any(value => value.IsSecret) != true) return plan;
        return plan with { Text = Hide(plan.Text, values), Roots = [.. plan.Roots.Select(Node)] };

        PlanNode Node(PlanNode node) => node with
        {
            Operation = Hide(node.Operation, values),
            Detail = Hide(node.Detail, values),
            Match = Hide(node.Match, values),
            Filter = Hide(node.Filter, values),
            Children = [.. node.Children.Select(Node)],
        };
    }

    /// <summary>A server can repeat a value as it arrived, or as it writes it in SQL or in JSON.</summary>
    private static IEnumerable<string> Forms(ParameterValue value)
    {
        if (value.Text is not { Length: > 0 } text) yield break;
        yield return text;
        if (value.Type is not ParameterType.Text && value.Problem == null)
        {
            yield return text.Trim();
            yield return Convert.ToString(value.Value, CultureInfo.InvariantCulture)!;
        }
        foreach (var quoted in new[] { text.Replace("'", "''"), text.Replace("\\", "\\\\").Replace("'", "\\'"), text.Replace("\\", "\\\\").Replace("'", "''") })
        {
            yield return quoted;
            yield return quoted.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        }
    }

    /// <param name="isCut">Servers cut what they repeat, so the start of a value is also hidden if what follows is not more of it.</param>
    private static string Hide(string text, string form, bool isCut)
    {
        // Something shorter could be anything. It only counts as a whole word.
        const int Start = 4;
        if (isCut && form.Length <= Start) return text;
        var start = isCut ? form[..Start] : form;
        var result = new StringBuilder();
        var copied = 0;
        for (var at = 0; (at = text.IndexOf(start, at, StringComparison.Ordinal)) >= 0;)
        {
            var end = at + start.Length;
            while (end < text.Length && end - at < form.Length && text[end] == form[end - at]) end++;
            var isIt = isCut ? end == text.Length || text[end] is '\'' or '"' or '.' or '…'
                : form.Length >= Start || !((at > 0 && char.IsLetterOrDigit(text[at - 1])) || (end < text.Length && char.IsLetterOrDigit(text[end])));
            if (!isIt)
            {
                at++;
                continue;
            }
            result.Append(text, copied, at - copied).Append(Hidden);
            at = copied = end;
        }
        return copied == 0 ? text : result.Append(text, copied, text.Length - copied).ToString();
    }
}
