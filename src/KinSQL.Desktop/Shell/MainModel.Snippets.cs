using System.Collections.ObjectModel;
using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Shell;

public sealed partial class MainModel
{
    public ObservableCollection<Snippet> Snippets { get; } = [];

    /// <summary>The ones that can be used with a database. One that is only for it hides another with the same name that is for all.</summary>
    /// <param name="provider">Without it, only the ones that are for all.</param>
    public IEnumerable<Snippet> SnippetsFor(DatabaseProvider? provider) => Snippets
        .Where(snippet => snippet.Provider.Length == 0 || snippet.Provider == provider?.Id)
        .OrderByDescending(snippet => snippet.Provider.Length > 0)
        .DistinctBy(snippet => snippet.Name, StringComparer.CurrentCultureIgnoreCase)
        .OrderBy(snippet => snippet.Name, StringComparer.CurrentCultureIgnoreCase);

    private void ReadSnippets()
    {
        Snippets.Clear();
        foreach (var snippet in _data?.Snippets() ?? []) Snippets.Add(snippet);
    }

    public Task NewSnippetAsync(string text = "", string provider = "") => EditSnippetAsync(new(Guid.NewGuid().ToString("N"), "", provider, text));

    /// <summary>Asks for its name, its engine and its text, and saves it.</summary>
    public async Task EditSnippetAsync(Snippet snippet)
    {
        if (_data == null || await _dialogs.EditSnippetAsync(snippet, CheckSnippet) is not { } changed) return;
        await WriteAsync(data => data.Save(changed));
        ReadSnippets();
    }

    /// <returns>Why it cannot be saved, or null.</returns>
    private string? CheckSnippet(Snippet snippet)
    {
        if (snippet.Name.Length == 0) return T.NameNeeded;
        if (snippet.Text.Trim().Length == 0) return T.SnippetNeedsText;
        if (snippet.Text.Length > SnippetText.MaxLength) return T.SnippetTooLong(SnippetText.MaxLength);
        if (Snippets.Any(other => other.Id != snippet.Id && other.Provider == snippet.Provider && other.Name.Equals(snippet.Name, StringComparison.CurrentCultureIgnoreCase))) return T.SnippetExists(snippet.Name);
        // A password would be saved as it is. It is not taken out without saying it, because the snippet would not be the one that was written.
        return Providers.All.Any(provider => SqlSecrets.Hide(snippet.Text, provider.Dialect.Syntax) != snippet.Text) ? T.SnippetHasSecret : null;
    }

    public async Task DeleteSnippetAsync(Snippet snippet)
    {
        if (!await _dialogs.ConfirmAsync(T.DeleteSnippet(snippet.Name), T.Delete)) return;
        await WriteAsync(data =>
        {
            data.DeleteSnippet(snippet.Id);
            data.Clean();
        });
        ReadSnippets();
    }
}
