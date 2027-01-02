using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Tables;

namespace KinSQL.Desktop.Explorer;

public sealed partial class ExplorerView : UserControl
{
    private const double SmallestTree = 124;

    /// <summary>The tools, in the order in which they are shown.</summary>
    private static readonly PageKind[] ToolKinds = [PageKind.Diagram, PageKind.Statistics, PageKind.Processes, PageKind.Plan, PageKind.History, PageKind.Roles, PageKind.Backups];

    private bool _showing;

    public ExplorerView()
    {
        InitializeComponent();
        Rows.AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        Rows.DoubleTapped += OnDoubleTapped;
        Rows.AddHandler(KeyDownEvent, OnRowsKey, RoutingStrategies.Tunnel);
        Tools.ItemTemplate = PreferencesItem.ItemTemplate = Ui.Template<Tool>(tool =>
        {
            var row = Ui.Row(10, Ui.Icon(PageTab.IconOf(tool.Kind)), Ui.Line(Texts.Current.Page(tool.Kind)));
            return row;
        });
        PreferencesItem.ItemsSource = new[] { new Tool(PageKind.Preferences) };
        FilterBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            SearchEverything();
        };
        SearchButton.Click += (_, _) => SearchEverything();
        // The tools follow the tree, and stay in sight when it is longer than the room that it has.
        Parts.SizeChanged += (_, _) => FitTree();
        ToolsPart.SizeChanged += (_, _) => FitTree();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainModel model) return;
            model.Connections.CollectionChanged += (_, _) => ShowNothing(model);
            ShowNothing(model);
        };
    }

    /// <summary>The box only leaves out what is already open. This asks the server.</summary>
    private void SearchEverything() => Window?.FindObject(FilterBox.Text?.Trim() ?? "");

    public sealed record Tool(PageKind Kind);

    internal MainWindow? Window { get; set; }

    private void FitTree()
    {
        // In a low window the tools have to be scrolled, so they never cover the preferences.
        Tools.MaxHeight = Math.Max(SmallestTree, Parts.Bounds.Height - SmallestTree - (ToolsPart.Bounds.Height - Tools.Bounds.Height) - 14);
        TreePart.MaxHeight = Math.Max(SmallestTree, Parts.Bounds.Height - ToolsPart.Bounds.Height - 14);
    }

    private void ShowNothing(MainModel model)
    {
        Nothing.IsVisible = model.Connections.Count == 0;
        Rows.IsVisible = model.Connections.Count > 0;
    }

    /// <summary>Only the tools that the database has.</summary>
    internal void ShowTools(DatabaseProvider? provider)
    {
        var tools = ToolKinds.Where(kind => kind == PageKind.History || (provider != null && (kind is not (PageKind.Processes or PageKind.Roles) || provider.HasSessions))).Select(kind => new Tool(kind)).ToList();
        if (Tools.ItemsSource is List<Tool> shown && shown.SequenceEqual(tools)) return;
        _showing = true;
        var selected = Tools.SelectedItem;
        Tools.ItemsSource = tools;
        Tools.SelectedItem = selected;
        _showing = false;
    }

    /// <summary>Marks the tool that is open.</summary>
    internal void ShowPage(PageKind? kind)
    {
        _showing = true;
        Tools.SelectedItem = Tools.Items.OfType<Tool>().FirstOrDefault(tool => tool.Kind == kind);
        PreferencesItem.SelectedItem = PreferencesItem.Items.OfType<Tool>().FirstOrDefault(tool => tool.Kind == kind);
        _showing = false;
    }

    private void OnTool(object? sender, SelectionChangedEventArgs e)
    {
        if (_showing || (sender as ListBox)?.SelectedItem is not Tool tool) return;
        if (tool.Kind == PageKind.Plan) Window?.OpenPlan();
        else Model.OpenPage(tool.Kind);
    }

    private void OnConnections(object? sender, RoutedEventArgs e) => Model.OpenPage(PageKind.Connections);

    private MainModel Model => (MainModel)DataContext!;
    private ExplorerRow? Selected => Model.Explorer.Selected;

    private static ExplorerRow? RowOf(object? source) => (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as ExplorerRow;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        // With the right button, the menu is of what is under the pointer.
        if (e.GetCurrentPoint(Rows).Properties.IsRightButtonPressed && RowOf(e.Source) is { } pointed) Model.Explorer.Selected = pointed;
        for (var at = e.Source as Visual; at != null && at != Rows; at = at.GetVisualParent())
        {
            // Making a table does not open or close the group.
            if (at is Button) return;
            if (at is not Panel { Tag: "toggle" } || RowOf(at) is not { } row) continue;
            _ = Model.Explorer.ToggleAsync(row);
            e.Handled = true;
            return;
        }
    }

    private void OnNewTable(object? sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) Model.NewTable(row.Connection, row.Schema);
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) == null && RowOf(e.Source) is { } row) Open(row);
    }

    private void Open(ExplorerRow row)
    {
        if (row.IsData) _ = Model.OpenTableAsync(row);
        else if (row.Stored is { } stored) _ = Model.OpenStoredAsync(row.Connection, stored);
        else _ = Model.Explorer.ToggleAsync(row);
    }

    private void OnRowsKey(object? sender, KeyEventArgs e)
    {
        if (Selected is not { } row) return;
        if (e.Key == Key.Enter) Open(row);
        else if (e.Key == Key.Right && row.CanExpand && !row.IsExpanded) _ = Model.Explorer.ExpandAsync(row);
        // It is still being read, and nobody wants it any more.
        else if (e.Key == Key.Left && row.Loading != null) _ = Model.Explorer.ToggleAsync(row);
        else if (e.Key == Key.Left && row.IsExpanded) Model.Explorer.Collapse(row);
        else if (e.Key == Key.Left && row.Parent is { } parent) Model.Explorer.Selected = parent;
        else if (e.Key == Key.F5) _ = Model.Explorer.RefreshAsync(row);
        else return;
        e.Handled = true;
    }

    private void OnMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var t = Texts.Current;
        Menu.Items.Clear();
        if (Selected is not { Kind: not ExplorerKind.Message } row)
        {
            Add(t.NewConnection, IconKind.Plus, () => Model.NewConnectionCommand.Execute(null));
            return;
        }
        var (connection, isView) = (row.Connection, row.Kind == ExplorerKind.View);
        if (row.IsData)
        {
            Add(t.ViewRows, IconKind.Columns3, () => _ = Model.OpenTableAsync(row));
            Add(isView ? t.ViewDefinition : t.ViewStructure, isView ? IconKind.CodeXml : IconKind.ListTree, () => _ = Model.OpenTableAsync(row, isView ? TablePart.Definition : TablePart.Structure));
        }
        if (row.Stored is { } stored) Add(t.ViewDefinition, IconKind.CodeXml, () => _ = Model.OpenStoredAsync(connection, stored));
        if (row.Kind is ExplorerKind.Schema or ExplorerKind.Tables) Add(t.NewTableLabel, IconKind.Plus, () => Model.NewTable(connection, row.Schema), connection.CanWrite);
        Add(t.NewQuery, IconKind.SquarePen, () => Model.Open(connection, row.Schema));
        if (row.IsConnection || row.Kind == ExplorerKind.Schema) Add(t.RunFile, IconKind.Play, () => _ = Model.RunFileAsync(row), connection.CanWrite);
        if (row.IsData)
        {
            Separate();
            Add(t.ExportTable, IconKind.Download, () => _ = Model.ExportTableAsync(row));
            if (row.Object is { } source) Add(t.CheckTransfer, IconKind.ShieldCheck, () => _ = Model.CheckTransferAsync(connection, source));
            // A view is not a place for rows.
            if (row.Object is { Kind: Core.Connections.ObjectKind.Table }) Add(t.ImportCsv, IconKind.Upload, () => _ = Model.ImportCsvAsync(row), connection.CanWrite);
        }
        Separate();
        if (!row.IsConnection && !row.IsGroup) Add(t.CopyName, IconKind.Copy, () => _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(row.Stored?.Name ?? row.Name));
        if (connection.IsConnected) Add(t.Refresh, IconKind.RefreshCw, () => _ = Model.Explorer.RefreshAsync(row));
        if (row.IsData && Window is { } window)
        {
            Separate();
            Add(isView ? t.DropView : t.DropTable, IconKind.Trash2, () => _ = DropForm.AskAsync(window, connection, row.Object!), connection.CanWrite, isDanger: true);
        }
        if (!row.IsConnection) return;
        if (connection.IsConnected) Add(t.Disconnect, IconKind.Unplug, () => _ = Model.AskToDisconnectAsync(connection));
        else Add(t.Connect, IconKind.Link, () => _ = Model.Explorer.ExpandAsync(row));
        if (connection.Profile.Options.Hops.Count > 0) Add(t.ForgetHosts, IconKind.ShieldCheck, () => _ = Model.ForgetSshHostsAsync(connection));
        Add(t.Edit, IconKind.Pencil, () => _ = Model.EditConnectionAsync(connection));
        Separate();
        Add(t.Delete, IconKind.Trash2, () => _ = Model.DeleteConnectionAsync(connection), isDanger: true);

        void Separate()
        {
            if (Menu.Items.LastOrDefault() is MenuItem) Menu.Items.Add(new Separator());
        }

        // What needs to change data is shown, and says why it cannot be used.
        void Add(string text, IconKind icon, Action run, bool isAllowed = true, bool isDanger = false) =>
            Menu.Items.Add(Ui.Item(text, icon, run, isAllowed, isAllowed ? "" : t.ReadOnly, isDanger));
    }
}
