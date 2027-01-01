using Avalonia.Controls;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Tools;

/// <summary>A page that shows something of a server, says when it was read and reads it again.</summary>
internal abstract class ToolPage : UserControl, IPage
{
    protected static readonly Texts T = Texts.Current;

    private readonly TextBlock _stamp = Ui.Line("", "small mono ink2");
    private readonly StackPanel _when;
    private readonly TextBlock _place = Ui.Line("", "small mono ink2");
    private readonly Button _refresh;
    private readonly ContentControl _problem = new();
    private readonly ContentControl _body = new();
    private readonly ComboBox _schemas = new ComboBox { Name = "ToolSchema", MinWidth = 130, IsVisible = false }.Named(T.Schema);
    private readonly string _kind;
    private bool _isReading;
    private bool _hasRead;
    private bool _isFilling;

    protected ToolPage(PageTab tab, MainWindow window, string title, string kind = "", bool saysWhen = true)
    {
        (Tab, Window, _place.Name) = (tab, window, "PlaceText");
        _when = Ui.Row(7, Ui.Icon(IconKind.Clock, "ink2"), _stamp);
        _when.Margin = new(0, 0, 4, 0);
        // A page that is a document has a smaller head, and says what kind it is.
        var isDocument = kind.Length > 0;
        _kind = kind;
        _refresh = Ui.Button(T.Refresh, () => _ = RefreshAsync(), IconKind.RefreshCw, isDocument || !saysWhen ? "sq" : "", "RefreshToolButton");
        Actions = Ui.Row(8);
        var icon = Ui.Icon(IconKind.Database, "ink2").Docked(Dock.Left);
        icon.Margin = new(0, 0, 8, 0);
        // A row gives all the width that is asked for. This one cuts the text when there is no room.
        var crumb = isDocument ? _place : (Control)new DockPanel { Children = { icon, _place } };
        if (!saysWhen) _when.IsVisible = false;
        if (isDocument) (_when.IsVisible, _place.FontSize) = (false, 10.5);
        Content = new DockPanel
        {
            Children =
            {
                new Border { Child = Ui.Spread(Ui.Column(1, Ui.Line(title, isDocument ? "doc" : "page"), crumb), _when, _schemas, Actions, _refresh) }.With(isDocument ? "head" : "head big").Docked(Dock.Top),
                _problem.Docked(Dock.Top),
                _body,
            },
        };
        _schemas.SelectionChanged += (_, _) =>
        {
            if (_isFilling || _schemas.SelectedItem is not string schema || schema == Schema) return;
            Tab.Schema = schema;
            _ = RefreshAsync();
        };
        ShowPlace();
    }

    protected PageTab Tab { get; }
    protected MainWindow Window { get; }
    protected Connection Connection => Tab.Connection!;
    protected string Schema => Tab.Schema;

    /// <summary>What the page can do, next to the button that reads it again.</summary>
    protected StackPanel Actions { get; }

    /// <summary>It shows a schema, and the user chooses which.</summary>
    protected virtual bool HasSchema => false;

    protected Control? Body { get => _body.Content as Control; set => _body.Content = value; }

    /// <summary>Asks for everything, and then shows it. If it fails, what was seen stays.</summary>
    protected abstract Task ReadAsync(SqlSession session, CancellationToken cancel);

    /// <summary>It has read what it shows, and it is not reading it again.</summary>
    internal bool IsReady => _hasRead && !_isReading;

    /// <summary>The first time it is read alone. After that, the user says when.</summary>
    public virtual void Shown()
    {
        if (!_hasRead) _ = RefreshAsync();
    }

    private void ShowPlace() => _place.Text = Tab.Connection is not { } connection ? "" : string.Join("  /  ", new[] { connection.DatabaseName, _kind.Length > 0 ? _kind : connection.ServerVersion.Length > 0 ? connection.ServerVersion : connection.Provider.Name });

    public async Task RefreshAsync()
    {
        if (_isReading) return;
        if (Tab.Connection is not { } connection)
        {
            _refresh.IsEnabled = _when.IsVisible = false;
            Body = Ui.Empty(T.NoConnectionHere, T.ChooseConnectionText);
            return;
        }
        _isReading = _hasRead = true;
        _refresh.IsEnabled = false;
        _stamp.Text = T.Asking;
        try
        {
            if (!connection.IsConnected && !await Window.Model.ConnectAsync(connection))
            {
                _hasRead = false;
                Fail(T.NotConnectedYet);
                return;
            }
            ShowPlace();
            var session = await Tab.SessionAsync(connection);
            await ChooseSchemaAsync(connection, session);
            await ReadAsync(session, Tab.Closed.Token);
            _problem.Content = null;
            _stamp.Text = T.Stamp(DateTimeOffset.Now);
            _last = _stamp.Text;
        }
        catch (Exception) when (Tab.Closed.IsCancellationRequested)
        {
            // Nobody sees it any more.
        }
        catch (Exception error)
        {
            Fail(Errors.Describe(error));
        }
        finally
        {
            _isReading = false;
            _refresh.IsEnabled = true;
        }
    }

    private string _last = "–";

    private void Fail(string problem)
    {
        _stamp.Text = _last;
        Say("bad", T.CouldNotRefresh, problem);
    }

    /// <summary>Shows something over the page, until it is read again.</summary>
    protected void Say(string kind, string title, string text = "")
    {
        var note = Ui.Note(kind, kind == "ok" ? IconKind.CircleCheck : IconKind.CircleAlert, title, text);
        note.Name = "ToolNote";
        note.Margin = new(16, 12, 16, 0);
        _problem.Content = note;
    }

    private async Task ChooseSchemaAsync(Connection connection, SqlSession session)
    {
        if (!HasSchema || connection.Catalog is not { } catalog) return;
        var schemas = await catalog.SchemasAsync();
        if (Schema.Length == 0 || !schemas.Contains(Schema)) Tab.Schema = session.DefaultSchema.Length > 0 ? session.DefaultSchema : schemas.FirstOrDefault(name => !IsOfTheSystem(name)) ?? "";
        _isFilling = true;
        _schemas.ItemsSource = schemas;
        _schemas.SelectedItem = Schema;
        _schemas.IsVisible = schemas.Count > 1;
        _isFilling = false;
    }

    private static bool IsOfTheSystem(string schema) => schema is "information_schema" or "mysql" or "performance_schema" or "sys" or "pg_catalog" or "pg_toast";

    /// <summary>Part of the drivers works before the first wait, and the window would stop.</summary>
    protected static Task<TResult> Ask<TResult>(Func<Task<TResult>> ask) => Task.Run(ask);
}
