using KinSQL.Core.Sql;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Queries;

/// <summary>
/// The values of the parameters. They are only here and in the results, so they are lost when the tab is closed, and nothing
/// that is saved has them: the history, the drafts and the saved queries have the text with the names.
/// </summary>
public sealed partial class QueryTab
{
    private readonly Dictionary<string, ParameterValue> _values = new(StringComparer.Ordinal);

    /// <summary>Where the parameters of each text are. Away from the window, because a script can be very long.</summary>
    /// <exception cref="QueryRefusedException">One of them has also the marks of the database.</exception>
    private async Task<IReadOnlyList<ParameterMark>[]> FindParametersAsync(IReadOnlyList<string> texts)
    {
        if (!_host.UsesParameters || !texts.Any(text => text.Contains(':'))) return [.. texts.Select(_ => Array.Empty<ParameterMark>())];
        var syntax = Document.Dialect.Syntax;
        var found = await Task.Run(() => texts.Select(text =>
        {
            var marks = SqlParameters.Find(text, syntax);
            if (marks.Count > 0 && SqlParameters.OtherMark(text, syntax) is { } other) throw new Core.Connections.QueryRefusedException(new(RefusalReason.OtherMarks, other));
            return marks;
        }).ToArray());
        _waiting!.Token.ThrowIfCancellationRequested();
        return found;
    }

    /// <summary>Asks for the values of all of them at once. Nothing has run yet.</summary>
    /// <returns>The values of each text: null if it has no parameters. Null instead of a list if the user goes back.</returns>
    private async Task<IReadOnlyList<ParameterValue>?[]?> AskValuesAsync(IReadOnlyList<(string Sql, IReadOnlyList<ParameterMark> Marks)> texts, Connection connection, string action)
    {
        if (texts.All(text => text.Marks.Count == 0)) return new IReadOnlyList<ParameterValue>?[texts.Count];
        // A script can have thousands of them, and the window would wait.
        var (names, counts) = await Task.Run(() => (texts.Select(text => SqlParameters.Names(text.Sql, text.Marks)).ToArray(),
            texts.SelectMany(text => text.Marks.Where(mark => mark.IsCount).Select(mark => mark.Name(text.Sql))).ToHashSet(StringComparer.Ordinal)));
        _waiting!.Token.ThrowIfCancellationRequested();
        var known = names.SelectMany(all => all).Distinct(StringComparer.Ordinal).Select(name => _values.GetValueOrDefault(name)
            ?? new ParameterValue(name, counts.Contains(name) ? ParameterType.Integer : ParameterType.Text, "", SqlSecrets.IsSecretName(name))).ToList();
        var request = new ParametersRequest(known, Document.Dialect, connection.Name, connection.Profile.Environment == DatabaseEnvironment.Production, action);
        var answer = await _host.Dialogs.AskParametersAsync(request);
        // The tab can have been closed while it was asked.
        _waiting!.Token.ThrowIfCancellationRequested();
        if (answer == null) return null;
        foreach (var value in answer) _values[value.Name] = value;
        return [.. names.Select(all => all.Count == 0 ? null : (IReadOnlyList<ParameterValue>)[.. all.Select(name => _values[name])])];
    }

    /// <summary>What the user has to see before it runs.</summary>
    private static string ToConfirm(IEnumerable<Ready> statements)
    {
        var all = statements.ToList();
        return ParameterTexts.WithValues(Join(all.Select(statement => statement.Sql)), all.SelectMany(statement => statement.Values ?? []));
    }
}
