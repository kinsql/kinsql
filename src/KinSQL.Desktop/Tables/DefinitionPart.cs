using Avalonia.Controls;
using Avalonia.Input.Platform;
using KinSQL.Core.Structure;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Tables;

/// <summary>The SQL that makes the table again.</summary>
internal sealed class DefinitionPart : DockPanel, IPage
{
    private static readonly Texts T = Texts.Current;

    private readonly TableTab _tab;
    private readonly SqlDocument _document;
    private readonly HashSet<DefinitionKind> _hidden = [DefinitionKind.Grant];
    private readonly StackPanel _checks = Ui.Row(16);
    private readonly TextBlock _lines = Ui.Line("", "mono small");
    private readonly TextBlock _status = Ui.Line("");
    private IReadOnlyList<SqlPart> _parts = [];
    private TableDetails? _read;

    private sealed record SqlPart(DefinitionKind Kind, string Sql);

    public DefinitionPart(TableTab tab, MainWindow window)
    {
        _tab = tab;
        var connection = tab.Connection!;
        _document = new(connection.Provider.Dialect);
        _lines.Name = "DefinitionLines";
        var editor = new SqlEditor { Sql = _document, IsReadOnly = true, Name = "DefinitionEditor" }.Named(T.Definition);
        editor.Apply(window.Model.Settings);
        var copy = Ui.Button(T.Copy, () => _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(_document.Text.Text), IconKind.Copy);
        var open = Ui.Button(T.OpenInEditor, () => window.Model.Open(connection, tab.Item.Schema, _document.Text.Text, tab.Title), IconKind.CodeXml);
        Children.Add(new Border { Child = Ui.Spread(_checks, copy, open) }.With("bar").Docked(Dock.Top));
        Children.Add(new Border { Child = Ui.Spread(_status, _lines) }.With("foot").Docked(Dock.Bottom));
        Children.Add(editor);
    }

    public void Shown() => _ = ReadAsync();

    private async Task ReadAsync()
    {
        if (_tab.Connection?.Catalog is not { } catalog || _read == _tab.Details) return;
        _status.Text = T.Loading;
        try
        {
            _parts = [.. (await catalog.DefineAsync(_tab.Item)).Select(part => new SqlPart(part.Kind, part.Sql))];
            _read = _tab.Details;
            _status.Text = T.OnlyToRead;
        }
        catch (Exception error)
        {
            _status.Text = Errors.Describe(error);
        }
        // Only what can be left out has something to choose.
        _checks.Children.Clear();
        foreach (var kind in _parts.Select(part => part.Kind).Where(kind => kind != DefinitionKind.Object).Distinct())
        {
            _checks.Children.Add(Ui.Check(T.Name(kind), !_hidden.Contains(kind), isOn =>
            {
                if (isOn) _hidden.Remove(kind);
                else _hidden.Add(kind);
                Show();
            }));
        }
        Show();
    }

    private void Show()
    {
        var text = new System.Text.StringBuilder();
        DefinitionKind? before = null;
        foreach (var part in _parts.Where(part => !_hidden.Contains(part.Kind)))
        {
            if (before != null) text.Append(before == part.Kind && !part.Sql.Contains('\n', StringComparison.Ordinal) ? "\n" : "\n\n");
            text.Append(part.Sql.TrimEnd().TrimEnd(';')).Append(';');
            before = part.Kind;
        }
        _document.Text.Text = text.ToString();
        _lines.Text = T.LineCount(_document.Text.LineCount);
    }
}

/// <summary>The query of a view, to look at it and to change it, with its rows below.</summary>
internal sealed class ViewPart : DockPanel, IPage
{
    private static readonly Texts T = Texts.Current;

    private readonly TableTab _tab;
    private readonly MainWindow _window;
    private readonly SqlDocument _document;
    private readonly SqlEditor _editor;
    private readonly RowsPanel _rows;
    private readonly Button _save, _discard;
    private readonly Panel _badge = new();
    private readonly StackPanel _depends = Ui.Column(8);
    private string _saved = "";
    private TableDetails? _read;

    public ViewPart(TableTab tab, MainWindow window)
    {
        (_tab, _window) = (tab, window);
        var connection = tab.Connection!;
        _document = new(connection.Provider.Dialect);
        _editor = new SqlEditor { Sql = _document, Name = "ViewEditor", Schema = tab.Item.Schema, Catalog = () => connection.Catalog }.Named(T.Definition);
        _editor.Apply(window.Model.Settings);
        _rows = new(tab.Rows) { Empty = (T.NoRowsTitle, "") };
        _save = Ui.Button(T.SaveView, Save, IconKind.Save, "primary", "SaveViewButton");
        _discard = Ui.Button(T.DiscardEdits, () => _document.Text.Text = _saved, IconKind.Undo2, "ghost", "DiscardViewButton");
        var refresh = Ui.Button(T.Refresh, () => _ = tab.ReadRowsAsync(tab.Offset), IconKind.RefreshCw);
        _document.Text.TextChanged += (_, _) =>
        {
            tab.HasNewText = _read != null && _document.Text.Text != _saved;
            tab.Message = "";
            Show();
        };
        var materialized = tab.Details is { IsMaterialized: true };
        var note = materialized ? Ui.Note("info", IconKind.Info, T.MaterializedTitle, T.MaterializedText)
            : connection.Provider.Tables.TracksViews ? Ui.Note("info", IconKind.Info, T.ViewKeepsColumns, T.ViewKeepsColumnsText)
            : connection.Provider.IsFile ? Ui.Note("info", IconKind.Info, T.ViewIsMadeAgain, T.ViewIsMadeAgainText) : null;
        var side = Ui.Column(0, new Border { Child = Ui.Column(10, Ui.Text(T.DependsOn, "bold"), _depends) }.With("sec"));
        if (note != null) side.Children.Add(new Border { Child = note }.With("sec"));
        var below = new DockPanel
        {
            Children =
            {
                new Border { Child = Ui.Spread(Ui.Row(8, Ui.Line(T.Preview, "section"), _badge), refresh) }.With("bar").Docked(Dock.Top),
                new Border { Child = Ui.Scroll(side) }.With("aside").Docked(Dock.Right),
                _rows,
            },
        };
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch }.With("split").Named(T.ResizeResults);
        Children.Add(new Border { Child = Ui.Spread(Ui.Line(T.Definition, "section"), _discard, _save) }.With("bar").Docked(Dock.Top));
        Children.Add(new ChangeFoot(tab, Ui.Line(T.ViewLoaded)).Docked(Dock.Bottom));
        Children.Add(new Grid { RowDefinitions = new("216*,8,340*"), Children = { _editor, splitter.At(0, 1), below.At(0, 2) } });
        _rows.Changed += Show;
        tab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StructureTab.IsWorking)) Show();
            else if (e.PropertyName == nameof(TableTab.Details)) _ = ReadAsync();
        };
        connection.PropertyChanged += (_, _) => Show();
        Show();
    }

    public void Shown() => _ = ReadAsync();

    private async Task ReadAsync()
    {
        if (_tab.Connection?.Catalog is not { } catalog || _tab.Details is not { } details || _read == details) return;
        try
        {
            var parts = await catalog.DefineAsync(_tab.Item);
            _saved = string.Join("\n\n", parts.Where(part => part.Kind == DefinitionKind.Object).Select(part => part.Sql.TrimEnd().TrimEnd(';') + ";"));
            _read = details;
            // What the user is writing stays.
            if (!_tab.HasNewText) _document.Text.Text = _saved;
        }
        catch (Exception error)
        {
            _tab.Message = Errors.Describe(error);
        }
        _depends.Children.Clear();
        foreach (var item in details.DependsOn)
        {
            var name = item.Schema.Length > 0 ? $"{item.Schema}.{item.Name}" : item.Name;
            var open = Ui.Button(name, () => _ = _window.Model.OpenTableAsync(_tab.Connection, item), item.Kind == Core.Connections.ObjectKind.View ? IconKind.Eye : IconKind.PanelsTopLeft, "ghost mono");
            (open.HorizontalAlignment, open.Margin) = (Avalonia.Layout.HorizontalAlignment.Left, new(-12, -4));
            _depends.Children.Add(open);
        }
        if (details.DependsOn.Count == 0) _depends.Children.Add(Ui.Text(T.NotKnown, "muted"));
        Show();
    }

    private void Show()
    {
        var canWrite = _tab.Connection is { CanWrite: true } && _tab.Details is { IsMaterialized: false };
        _editor.IsReadOnly = !canWrite || _tab.IsWorking;
        _save.IsEnabled = canWrite && _tab.HasNewText && !_tab.IsWorking;
        ToolTip.SetTip(_save, _tab.Connection is { CanWrite: true } ? null : T.ReadOnly);
        ToolTip.SetShowOnDisabled(_save, true);
        _discard.IsVisible = _tab.HasNewText;
        _badge.Children.Clear();
        if (_rows.Grid.Store is { RowCount: > 0 } store) _badge.Children.Add(Ui.Badge(_tab.HasMore ? T.FirstRows(store.RowCount) : T.Rows(store.RowCount), "mono"));
    }

    public void Save()
    {
        if (_save.IsEnabled) _ = SaveAsync();
    }

    private async Task SaveAsync()
    {
        var text = _document.Text.Text;
        // Something else in this text would run too, and nobody expects that here.
        if (_document.Dialect.Classify(text).Kind != Core.Sql.StatementKind.Write || Core.Sql.SqlOutline.Read(text, _document.Dialect.Syntax).Statements.Count != 1 || !text.TrimStart().StartsWith("CREATE", StringComparison.OrdinalIgnoreCase))
        {
            _tab.Message = T.OnlyOneView;
            return;
        }
        if (!await _tab.ReplaceViewAsync(text.Trim().TrimEnd(';'))) return;
        _saved = text;
        _tab.HasNewText = false;
    }
}
