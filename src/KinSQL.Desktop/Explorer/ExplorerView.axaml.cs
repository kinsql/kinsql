using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Explorer;

public sealed partial class ExplorerView : UserControl
{
    private static readonly IBrush Iris = new SolidColorBrush(Color.Parse("#7F85F2")).ToImmutable();
    private static readonly IBrush Faint = new SolidColorBrush(Color.Parse("#8A91A8")).ToImmutable();

    public static readonly FuncValueConverter<ExplorerKind, Geometry?> Icons = new(kind =>
        Application.Current!.TryGetResource($"{(kind == ExplorerKind.Message ? ExplorerKind.Column : kind)}Icon", null, out var icon) ? icon as Geometry : null);

    public static readonly FuncValueConverter<ExplorerKind, IBrush?> Colors = new(kind =>
        kind is ExplorerKind.Column or ExplorerKind.Schema or ExplorerKind.Message ? Faint : Iris);

    public ExplorerView()
    {
        InitializeComponent();
        Rows.AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        Rows.DoubleTapped += OnDoubleTapped;
        Rows.AddHandler(KeyDownEvent, OnRowsKey, RoutingStrategies.Tunnel);
    }

    private MainModel Model => (MainModel)DataContext!;
    private ExplorerRow? Selected => Model.Explorer.Selected;

    private static ExplorerRow? RowOf(object? source) => (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as ExplorerRow;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        for (var at = e.Source as Visual; at != null && at != Rows; at = at.GetVisualParent())
        {
            if (at is not Panel { Tag: "toggle" } || RowOf(at) is not { } row) continue;
            _ = Model.Explorer.ToggleAsync(row);
            e.Handled = true;
            return;
        }
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (RowOf(e.Source) is { } row) Open(row);
    }

    private void Open(ExplorerRow row)
    {
        if (row.IsData) _ = Model.OpenTableAsync(row);
        else _ = Model.Explorer.ToggleAsync(row);
    }

    private void OnRowsKey(object? sender, KeyEventArgs e)
    {
        if (Selected is not { } row) return;
        if (e.Key == Key.Enter) Open(row);
        else if (e.Key == Key.Right && row.CanExpand && !row.IsExpanded) _ = Model.Explorer.ExpandAsync(row);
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
            Add(t.NewConnection, () => Model.NewConnectionCommand.Execute(null));
            return;
        }
        var connection = row.Connection;
        if (row.IsData) Add(t.ViewRows, () => _ = Model.OpenTableAsync(row));
        if (row.IsData) Add(t.ExportTable, () => _ = Model.ExportTableAsync(row));
        // A view is not a place for rows.
        if (row.Object is { Kind: Core.Connections.ObjectKind.Table } && row.IsData) Add(t.ImportCsv, () => _ = Model.ImportCsvAsync(row), connection.CanWrite);
        Add(t.NewQuery, () => Model.Open(connection, row.Schema));
        if (row.IsConnection || row.Kind == ExplorerKind.Schema) Add(t.RunFile, () => _ = Model.RunFileAsync(row), connection.CanWrite);
        if (!row.IsConnection) Add(t.CopyName, () => _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(row.Name));
        if (connection.IsConnected) Add(t.Refresh, () => _ = Model.Explorer.RefreshAsync(row));
        if (!row.IsConnection) return;
        Menu.Items.Add(new Separator());
        if (connection.IsConnected) Add(t.Disconnect, () => _ = Model.AskToDisconnectAsync(connection));
        else Add(t.Connect, () => _ = Model.Explorer.ExpandAsync(row));
        if (connection.Profile.Options.Hops.Count > 0) Add(t.ForgetHosts, () => _ = Model.ForgetSshHostsAsync(connection));
        Add(t.Edit, () => _ = Model.EditConnectionAsync(connection));
        Add(t.Delete, () => _ = Model.DeleteConnectionAsync(connection));

        // What needs to change data is shown, and says why it cannot be used.
        void Add(string text, Action run, bool isAllowed = true)
        {
            var item = new MenuItem { Header = isAllowed ? text : $"{text}  ({t.ReadOnly})", IsEnabled = isAllowed };
            item.Click += (_, _) => run();
            Menu.Items.Add(item);
        }
    }
}
