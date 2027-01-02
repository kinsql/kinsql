using Avalonia.Controls;
using Avalonia.Media;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Queries;

/// <summary>The name of a snippet, the engine that it is for, and its text.</summary>
internal sealed class SnippetForm : UserControl
{
    private static readonly Texts T = Texts.Current;

    private readonly Snippet _snippet;
    private readonly TextBox _name;
    private readonly ComboBox _engine;
    private readonly TextBox _text;

    public SnippetForm(Snippet snippet)
    {
        _snippet = snippet;
        _name = new TextBox { Name = "SnippetName", Text = snippet.Name, MaxLength = 100 }.Named(T.SnippetName);
        var selected = Providers.All.Select(provider => provider.Id).ToList().IndexOf(snippet.Provider) + 1;
        _engine = Ui.Choice([T.AllEngines, .. Providers.All.Select(provider => provider.Name)], selected).Named(T.SnippetEngine);
        (_engine.Name, _engine.HorizontalAlignment) = ("SnippetEngine", Avalonia.Layout.HorizontalAlignment.Stretch);
        _text = new TextBox { Name = "SnippetText", Text = snippet.Text, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Height = 190, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Top, Padding = new(10, 8) }.With("mono").Named("SQL");
        _name.AttachedToVisualTree += (_, _) => { _name.Focus(); _name.SelectAll(); };
        var first = new Grid { ColumnDefinitions = new("*,12,200"), Children = { Ui.Field(T.SnippetName, _name), Ui.Field(T.SnippetEngine, _engine).At(2) } };
        Content = Ui.Column(14, first, Ui.Field("SQL", _text, T.SnippetHelp));
    }

    public Snippet Value => _snippet with
    {
        Name = (_name.Text ?? "").Trim(),
        Provider = _engine.SelectedIndex > 0 ? Providers.All[_engine.SelectedIndex - 1].Id : "",
        Text = _text.Text ?? "",
    };
}
