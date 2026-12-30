using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Results;

/// <summary>Writes numbers as the user reads them. It is only to look at: what is copied or edited is always the value of the server.</summary>
internal static class Numbers
{
    public static string Show(string text, NumberFormat format)
    {
        var (group, point) = format switch
        {
            NumberFormat.PointAndComma => ('.', ','),
            NumberFormat.CommaAndPoint => (',', '.'),
            NumberFormat.SpaceAndComma => ('\u202f', ','),
            _ => ('\0', '\0'),
        };
        var start = text.StartsWith('-') ? 1 : 0;
        var at = text.IndexOf('.');
        var end = at < 0 ? text.Length : at;
        // One with an exponent, or something like Infinity, stays as it is.
        if (group == '\0' || end == start || text.AsSpan(start, end - start).ContainsAnyExceptInRange('0', '9') || (at >= 0 && text.AsSpan(at + 1).ContainsAnyExceptInRange('0', '9'))) return text;
        var shown = new System.Text.StringBuilder(text.Length + 8).Append(text, 0, start);
        for (var i = start; i < end; i++)
        {
            if (i > start && (end - i) % 3 == 0) shown.Append(group);
            shown.Append(text[i]);
        }
        return at < 0 ? shown.ToString() : shown.Append(point).Append(text, at + 1, text.Length - at - 1).ToString();
    }
}
