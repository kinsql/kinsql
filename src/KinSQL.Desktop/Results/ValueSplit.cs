using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Results;

/// <summary>
/// The rows, that are its first child, and at their right the panel of the selected value. The panel only exists while it is open.
/// Whether it is open and its width are the same for all the tabs.
/// </summary>
public sealed class ValueSplit : Grid
{
    private static readonly Texts T = Texts.Current;

    private const double Smallest = 280;
    private const double SmallestRows = 200;
    private const double LineWidth = 5;

    private readonly GridSplitter _line = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Width = LineWidth, MinWidth = LineWidth, HorizontalAlignment = HorizontalAlignment.Stretch }.Named(T.ResizeValue);
    private readonly Border _edge = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false }.Paint(Border.BackgroundProperty, "Line");
    private ResultGrid? _rows;
    private ValuePanel? _panel;
    private Settings? _settings;
    // There is no room for both, so the panel takes the place of the rows.
    private bool _isAlone;

    public ValueSplit()
    {
        _line.AddHandler(Thumb.DragCompletedEvent, (_, _) => Remember());
        _line.AddHandler(KeyUpEvent, (_, _) => Remember(), handledEventsToo: true);
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    private Control Body => Children[0];
    internal ValuePanel? Panel => _panel;

    internal void Watch(ResultGrid rows)
    {
        _rows = rows;
        rows.ValueAsked += Open;
    }

    /// <summary>The button that opens and closes it.</summary>
    internal Button MakeButton()
    {
        var button = Ui.Button(T.ShowValue, Toggle, IconKind.PanelLeft, "sq", "ValueButton");
        // The icon of the panel of the left, seen in a mirror.
        ((Icon)button.Content!).RenderTransform = new Avalonia.Media.ScaleTransform(-1, 1);
        return button;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Only while it is seen, or the preferences would keep the pages that were closed.
        _settings = Settings.Current;
        _settings.PropertyChanged += OnSettings;
        Show();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _settings?.PropertyChanged -= OnSettings;
        _settings = null;
        Show();
    }

    private void OnSettings(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Settings.ShowsValue)) Show();
    }

    private void Show()
    {
        if (_rows is not { } rows) return;
        if (_settings is { ShowsValue: true })
        {
            if (_panel != null) return;
            _panel = new ValuePanel(rows, Close);
            _isAlone = Bounds.Width > 0 && IsNarrow(Bounds.Width);
            Arrange();
            Children.AddRange([_line, _edge, _panel]);
        }
        else if (_panel is { } panel)
        {
            panel.Stop();
            _panel = null;
            Children.RemoveAll([_line, _edge, panel]);
            _isAlone = false;
            Arrange();
        }
    }

    private static bool IsNarrow(double width) => width < Smallest + SmallestRows + LineWidth;

    /// <summary>Puts the columns where they go.</summary>
    private void Arrange()
    {
        Body.IsVisible = !_isAlone;
        _line.IsVisible = _edge.IsVisible = !_isAlone;
        if (_panel == null) ColumnDefinitions = new("*");
        else if (_isAlone)
        {
            ColumnDefinitions = new("*");
            _panel.At(0);
        }
        else
        {
            var width = new ColumnDefinition(Math.Max(Smallest, _settings!.ValueWidth), GridUnitType.Pixel) { MinWidth = Smallest, MaxWidth = Most(Bounds.Width) };
            ColumnDefinitions = [new(1, GridUnitType.Star), new(GridLength.Auto), width];
            _line.At(1);
            _edge.At(1);
            _panel.At(2);
        }
    }

    private static double Most(double width) => width > 0 ? Math.Max(Smallest, width - SmallestRows - LineWidth) : double.PositiveInfinity;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_panel == null) return;
        var isAlone = IsNarrow(e.NewSize.Width);
        if (isAlone != _isAlone)
        {
            _isAlone = isAlone;
            // The columns cannot be others while they are being placed.
            Dispatcher.UIThread.Post(() => { if (_panel != null) Arrange(); });
        }
        else if (!isAlone && ColumnDefinitions.Count == 3) ColumnDefinitions[2].MaxWidth = Most(e.NewSize.Width);
    }

    private void Remember()
    {
        if (_settings != null && ColumnDefinitions.Count == 3) _settings.ValueWidth = Math.Round(ColumnDefinitions[2].ActualWidth);
    }

    internal void Toggle()
    {
        if (_panel == null) Open();
        else Close();
    }

    private void Open()
    {
        Settings.Current.ShowsValue = true;
        // It has to be in its place to have the keyboard.
        Dispatcher.UIThread.Post(() => _panel?.FocusContent(), DispatcherPriority.Loaded);
    }

    private void Close()
    {
        var hadFocus = _panel is { IsKeyboardFocusWithin: true } || _line.IsKeyboardFocusWithin || _isAlone;
        Settings.Current.ShowsValue = false;
        if (hadFocus) Dispatcher.UIThread.Post(() => _rows?.View.Focus(), DispatcherPriority.Loaded);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || e.KeyModifiers != KeyModifiers.None || _panel is not { IsKeyboardFocusWithin: true } && !_line.IsKeyboardFocusWithin) return;
        e.Handled = true;
        if (_isAlone) Close();
        else _rows?.View.Focus();
    }
}
