using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using KinSQL.Core.Editing;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Tables;

/// <summary>Chooses one of several foreign keys. Each one says its table, the schema and the columns.</summary>
internal sealed class LinkChooser : UserControl
{
    private static readonly Texts T = Texts.Current;

    private readonly LinkRequest _request;
    private readonly TextBox _find = Ui.Search(T.FindKey);
    private readonly ListBox _list = new ListBox { Name = "LinkList", MaxHeight = 330, IsVisible = false }.With("nav");
    private readonly TextBlock _status = Ui.Text(T.Loading, "ink2");
    private IReadOnlyList<RowLink>? _links;

    public LinkChooser(LinkRequest request)
    {
        _request = request;
        (_find.Name, _status.Name) = ("LinkFind", "LinkStatus");
        // It changes while the keyboard is in the box.
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _list.With("entries").Named(request.Title);
        _list.ItemTemplate = Ui.Template<RowLink>(Entry);
        _list.SelectionChanged += (_, _) => Changed?.Invoke();
        _list.DoubleTapped += (_, _) => { if (Chosen != null) Accepted?.Invoke(); };
        _find.TextChanged += (_, _) => Show();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        var content = Ui.Column(10, _find, _list, _status);
        if (request.Note.Length > 0) content.Children.Add(Ui.Text(request.Note, "small muted"));
        Content = content;
    }

    public RowLink? Chosen => _list.SelectedItem as RowLink;
    public event Action? Changed;
    public event Action? Accepted;

    public async Task LoadAsync(CancellationToken cancel)
    {
        try
        {
            _links = await _request.Load(cancel);
            Show();
        }
        catch (Exception error) when (!cancel.IsCancellationRequested)
        {
            _status.Text = Errors.Describe(error);
            _status.Classes.Set("bad", true);
        }
        catch (Exception)
        {
            // Nobody waits for it any more.
        }
    }

    private void Show()
    {
        if (_links is not { } links) return;
        var text = (_find.Text ?? "").Trim();
        var found = links.Where(link => new[] { link.Target.Name, link.Target.Schema, link.Name }.Concat(link.From).Concat(link.To).Any(name => name.Contains(text, StringComparison.CurrentCultureIgnoreCase))).ToList();
        _list.ItemsSource = found;
        _list.IsVisible = found.Count > 0;
        _list.SelectedIndex = found.Count > 0 ? 0 : -1;
        _status.Text = links.Count == 0 ? _request.Empty : found.Count == 0 ? T.NothingFound : "";
        _status.IsVisible = _status.Text.Length > 0;
        Changed?.Invoke();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.Up) || _list.ItemCount == 0) return;
        _list.SelectedIndex = (_list.SelectedIndex + (e.Key == Key.Down ? 1 : -1) + _list.ItemCount) % _list.ItemCount;
        _list.ScrollIntoView(_list.SelectedIndex);
        e.Handled = true;
    }

    /// <summary>The columns of this table and the ones of the other.</summary>
    internal static string ColumnsOf(RowLink link) => link.To.Count == 0 ? string.Join(", ", link.From) : $"{string.Join(", ", link.From)} → {string.Join(", ", link.To)}";

    private static Border Entry(RowLink link)
    {
        var columns = ColumnsOf(link);
        var first = Ui.Row(8, Ui.Line(link.Target.Name), Ui.Line(link.Target.Schema, "small muted"));
        var second = Ui.Line(columns, "mono small ink2");
        var words = Ui.Column(2, first, second);
        words.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        var name = Ui.Line(link.Name, "small muted");
        (name.MaxWidth, name.Margin) = (200, new(12, 0, 0, 0));
        var row = new Border { Height = 48, Child = new DockPanel { Children = { name.Docked(Dock.Right), words } } }.With("entry");
        var all = string.Join(", ", new[] { $"{link.Target.Schema}.{link.Target.Name}", columns, link.Name }.Where(part => part.Length > 0));
        AutomationProperties.SetName(row, all);
        ToolTip.SetTip(row, all);
        return row;
    }
}
