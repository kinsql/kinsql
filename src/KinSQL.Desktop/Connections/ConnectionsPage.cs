using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Threading;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Connections;

/// <summary>The saved connections, to look for one, to change it and to say how careful to be with it.</summary>
internal sealed class ConnectionsPage : UserControl, IPage
{
    private static readonly Texts T = Texts.Current;

    private readonly PageTab _tab;
    private readonly MainWindow _window;
    private readonly DataList<Connection> _list;
    private readonly TextBox _search = Ui.Search(T.SearchConnections, 290);
    private readonly Border _aside = new Border { Width = 254 }.With("aside");
    private readonly HashSet<Connection> _known = [];
    private readonly ContentControl _nothing = new() { IsHitTestVisible = false };
    private DatabaseEnvironment? _environment;
    private bool _isWaiting;

    public ConnectionsPage(PageTab tab, MainWindow window)
    {
        (_tab, _window) = (tab, window);
        var model = window.Model;
        _list = new(T.Connections,
        [
            new(T.Connection, "*", NameOf),
            new(T.Host, "236", connection => Ui.Line(connection.Provider.IsFile ? T.File : connection.Address, "mono")),
            new(T.Environment, "122", connection => EnvironmentOf(connection.Profile.Environment)),
            new(T.LastUsed, "128", connection => Ui.Line(connection.IsConnected ? T.Now : connection.LastUsed is { } last ? T.Moment(last) : T.NeverChecked)),
        ], "tall")
        { Opened = connection => _ = OpenAsync(connection), Chosen = ShowAside };
        _search.TextChanged += (_, _) => ShowAll();
        var environments = Ui.Segmented(T.Environment, [T.All, T.Development, T.Staging, T.Production], 0, chosen =>
        {
            _environment = chosen == 0 ? null : (DatabaseEnvironment)(chosen - 1);
            ShowAll();
        });
        var head = new Border
        {
            Child = Ui.Spread(Ui.Column(0, Ui.Line(T.Connections, "page"), Ui.Line(T.SavedHere, "crumb")),
                Ui.Button(T.ImportConnections, () => _ = ImportAsync(window), IconKind.Upload, name: "ImportConnectionsButton"),
                Ui.Button(T.NewConnection, () => model.NewConnectionCommand.Execute(null), IconKind.Plus, "primary")),
        }.With("head big");
        Content = new DockPanel
        {
            Children =
            {
                head.Docked(Dock.Top),
                new Border { Child = Ui.Spread(Ui.Row(8, _search), environments) }.With("bar").Docked(Dock.Top),
                _aside.Docked(Dock.Right),
                new Panel { Children = { _list, _nothing } },
            },
        };
        tab.FollowList(model.Connections, ShowAll);
        ShowAll();
        _list.Selected = model.CurrentConnection ?? model.Connections.FirstOrDefault();
    }

    public void Shown() => ShowAll();

    private void ShowAll()
    {
        var model = _window.Model;
        foreach (var connection in model.Connections)
        {
            if (_known.Add(connection)) _tab.Follow(connection, ShowSoon);
        }
        var written = (_search.Text ?? "").Trim();
        var found = model.Connections.Where(connection => (_environment == null || connection.Profile.Environment == _environment)
            && (written.Length == 0 || new[] { connection.Name, connection.Profile.Host, connection.Profile.Database }.Any(text => text.Contains(written, StringComparison.CurrentCultureIgnoreCase)))).ToList();
        _list.Show(found);
        if (_list.Selected == null && found.Count > 0) _list.Selected = found[0];
        _nothing.Content = found.Count > 0 ? null : model.Connections.Count == 0 ? Ui.Empty(T.NoConnections, T.NoConnectionsText) : Ui.Empty(T.NothingFound);
        ShowAside(_list.Selected);
    }

    // Several things change at once when it connects.
    private void ShowSoon()
    {
        if (_isWaiting) return;
        _isWaiting = true;
        Dispatcher.UIThread.Post(() =>
        {
            _isWaiting = false;
            ShowAll();
        });
    }

    private static Control NameOf(Connection connection)
    {
        var dot = new Ellipse { Margin = new(0, 0, 9, 0) }.With(connection.IsLost ? "dot bad" : connection.IsConnected ? "dot on" : "dot");
        return Ui.Row(0, dot, Ui.Column(0, Ui.Line(connection.Name, "bold"), Ui.Line(connection.DatabaseName, "small mono muted")));
    }

    private static Border EnvironmentOf(DatabaseEnvironment environment) => environment switch
    {
        DatabaseEnvironment.Production => Ui.Badge(T.Production, "warn", IconKind.Lock),
        DatabaseEnvironment.Staging => Ui.Badge(T.Staging, "info"),
        _ => Ui.Badge(T.Development),
    };

    private void ShowAside(Connection? connection)
    {
        _aside.IsVisible = connection != null;
        if (connection == null) return;
        var (model, profile) = (_window.Model, connection.Profile);
        var state = connection.IsLost ? T.Offline : connection.State switch { ConnectionState.Connected => T.Connected, ConnectionState.Connecting => T.Connecting, _ => T.NotConnected };
        var details = new List<(string, string)> { (T.Database, connection.DatabaseName) };
        if (!connection.Provider.IsFile)
        {
            details.Add((T.User, profile.User));
            details.Add(("SSL", T.ShortName(profile.Encryption)));
            details.Add((T.SshTunnel, profile.Options.Hops.Count == 0 ? T.No : profile.Options.Hops[^1].Host));
            details.Add((T.Password, "…"));
        }
        var shown = Ui.Details([.. details]);
        if (!connection.Provider.IsFile) _ = ShowPasswordAsync((TextBlock)shown.Children[^1]);

        var connect = connection.IsConnected
            ? Ui.Button(T.Disconnect, () => _ = model.AskToDisconnectAsync(connection), name: "DisconnectButton")
            : Ui.Button(T.Connect, () => _ = OpenAsync(connection), IconKind.Play, "primary", "ConnectButton");
        connect.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        connect.IsEnabled = connection.State != ConnectionState.Connecting;
        var isProduction = profile.Environment == DatabaseEnvironment.Production;
        var readOnly = Ui.Switch(!connection.CanWrite, isOn => _ = ProtectAsync(isOn));
        readOnly.Name = "ReadOnlySwitch";
        var confirms = Ui.Switch(connection.ConfirmsWrites, isOn => _ = model.ConfirmWritesAsync(connection, isOn), !isProduction);
        confirms.Name = "ConfirmSwitch";
        _aside.Child = Ui.Scroll(Ui.Column(0,
            new Border
            {
                Child = Ui.Column(12, Ui.Column(0, Ui.Text(connection.Name, "section"), Ui.Text($"{connection.Provider.Name} · {state}", "muted")), shown, connect,
                    Ui.Row(8, Ui.Button(T.EditShort, () => _ = model.EditConnectionAsync(connection), IconKind.Pencil), Ui.Button(T.Duplicate, () => _ = DuplicateAsync(), IconKind.Copy))),
            }.With("sec"),
            new Border { Child = Ui.Column(10, Ui.Text(T.Protection, "bold"), Row(T.ReadOnly, readOnly), Row(T.ConfirmsWrites, confirms), Ui.Text(isProduction ? $"{T.ProtectionText} {T.ProductionConfirms}" : T.ProtectionText, "small muted")) }.With("sec"),
            new Border { Child = Ui.Button(T.DeleteConnectionLabel, () => _ = model.DeleteConnectionAsync(connection), IconKind.Trash2, "ghost quiet") }.With("sec")));

        static DockPanel Row(string text, ToggleSwitch control) => Ui.Spread(Ui.Text(text, "ink2"), control.Named(text));

        async Task ShowPasswordAsync(TextBlock where) => where.Text = await model.HasPasswordAsync(connection) ? T.InStore : T.AskedEachTime;

        async Task ProtectAsync(bool isOn)
        {
            await model.AllowWritingAsync(connection, !isOn);
            // It could have been refused.
            ShowAside(_list.Selected);
        }

        async Task DuplicateAsync() => _list.Selected = await model.DuplicateConnectionAsync(connection);
    }

    private async Task OpenAsync(Connection connection)
    {
        var explorer = _window.Model.Explorer;
        if (explorer.Rows.FirstOrDefault(row => row.IsConnection && row.Connection == connection) is not { } row) return;
        explorer.Selected = row;
        if (!connection.IsConnected) await explorer.ExpandAsync(row);
    }

    internal static async Task ImportAsync(MainWindow window)
    {
        if (await window.PickFileAsync(T.ImportConnections, "*.json", "*.xml", "*.conf") is not { } path) return;
        ImportedConnections found;
        try
        {
            found = await Task.Run(() => ConnectionFiles.Read(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException)
        {
            await window.ShowAsync(new Dialog(T.ImportConnections, Dialog.Text(error is FormatException ? T.NotAConnectionFile : error.Message), T.Close) { IsNotice = true });
            return;
        }
        var boxes = found.Profiles.Select(profile => (Profile: profile, Box: Ui.Check($"{profile.Name}  ·  {Providers.Find(profile.Provider).Name}  ·  {(profile.Host.Length > 0 ? $"{profile.Host}:{profile.Port}" : profile.Database)}", true))).ToList();
        var content = Ui.Column(12, Ui.Text(T.ImportedText(found.Profiles.Count, found.Skipped), "ink2"));
        var list = Ui.Column(6);
        list.Children.AddRange(boxes.Select(box => box.Box));
        content.Children.Add(new Border { MaxHeight = 300, Child = Ui.Scroll(list) });
        if (boxes.Count > 0) content.Children.Add(Ui.Note("info", IconKind.Info, "", T.ImportedNote));
        if (!await window.ShowAsync(new Dialog(T.ImportConnections, content, boxes.Count > 0 ? T.Import : T.Close) { Icon = IconKind.Upload, IsNotice = boxes.Count == 0 })) return;
        await window.Model.AddConnectionsAsync([.. boxes.Where(box => box.Box.IsChecked == true).Select(box => box.Profile)]);
    }
}
