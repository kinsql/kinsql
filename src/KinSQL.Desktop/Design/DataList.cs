using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace KinSQL.Desktop.Design;

/// <param name="Width">Like the ones of a grid: 120, * or 2*.</param>
internal sealed record ListColumn<T>(string Header, string Width, Func<T, Control> Cell, bool IsRight = false)
{
    public bool IsCentered { get; init; }
}

/// <summary>A table of short lists, like the connections or the processes. Only the visible rows have controls.</summary>
internal sealed class DataList<T> : DockPanel where T : class
{
    private readonly ColumnDefinitions _shape;

    /// <param name="classes">mid or tall give more height to the rows, and grid draws lines between the columns.</param>
    public DataList(string name, IReadOnlyList<ListColumn<T>> columns, string classes = "")
    {
        var hasLines = classes.Contains("grid");
        _shape = new(string.Join(',', columns.Select(column => column.Width)));
        var header = new Grid { ColumnDefinitions = [.. _shape.Select(Copy)], Height = 32 };
        for (var i = 0; i < columns.Count; i++) header.Children.Add(Place(new TextBlock { Text = columns[i].Header, FontSize = 11.5 }.With("bold ink2"), columns[i], i, hasLines && i < columns.Count - 1));
        // The columns that take what is left also need room to be read. If there is not enough, the list is scrolled to the side.
        var page = new DockPanel { MinWidth = _shape.Sum(column => column.Width.IsAbsolute ? column.Width.Value : 160) };
        page.Children.Add(new Border { Child = header, BorderThickness = new(0, 0, 0, 1) }.Paint(Border.BackgroundProperty, "SurfaceApp").Paint(Border.BorderBrushProperty, "Line").Docked(Dock.Top));
        List = new ListBox
        {
            ItemTemplate = Ui.Template<T>(item =>
            {
                var row = new Grid { ColumnDefinitions = [.. _shape.Select(Copy)], Background = Avalonia.Media.Brushes.Transparent };
                for (var i = 0; i < columns.Count; i++) row.Children.Add(Place(columns[i].Cell(item), columns[i], i, hasLines && i < columns.Count - 1));
                return row;
            }),
        }.With($"rows {classes}".Trim()).Named(name);
        List.DoubleTapped += (_, _) => { if (Selected is { } item) Opened?.Invoke(item); };
        List.KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter || Selected is not { } item || Opened == null) return;
            e.Handled = true;
            Opened(item);
        };
        List.SelectionChanged += (_, _) => Chosen?.Invoke(Selected);
        page.Children.Add(List);
        Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = page });
    }

    public ListBox List { get; }
    public T? Selected { get => List.SelectedItem as T; set => List.SelectedItem = value; }

    /// <summary>With a double click or the key Enter.</summary>
    public Action<T>? Opened { get; set; }
    public Action<T?>? Chosen { get; set; }

    /// <summary>Selects a row, brings it into sight and gives it the keyboard.</summary>
    public void GoTo(T item)
    {
        Selected = item;
        List.ScrollIntoView(item);
        (List.ContainerFromItem(item) ?? List).Focus();
    }

    /// <summary>Keeps the selection if the same row is still there.</summary>
    public void Show(IReadOnlyList<T> items, Func<T, object>? key = null)
    {
        var selected = Selected;
        List.ItemsSource = items;
        if (selected != null) Selected = items.FirstOrDefault(item => key == null ? item.Equals(selected) : key(item).Equals(key(selected)));
    }

    private static ColumnDefinition Copy(ColumnDefinition column) => new(column.Width);

    private static Border Place(Control cell, ListColumn<T> column, int at, bool hasLine)
    {
        cell.VerticalAlignment = VerticalAlignment.Center;
        if (column.IsRight) cell.HorizontalAlignment = HorizontalAlignment.Right;
        if (column.IsCentered) cell.HorizontalAlignment = HorizontalAlignment.Center;
        var place = new Border { Child = cell, Padding = new Thickness(12, 0), ClipToBounds = true }.At(at);
        if (hasLine) place.Paint(Border.BorderBrushProperty, "LineSoft").BorderThickness = new(0, 0, 1, 0);
        return place;
    }
}
