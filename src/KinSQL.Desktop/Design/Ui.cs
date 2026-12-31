using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.VisualTree;
using KinSQL.Desktop.Editor;

namespace KinSQL.Desktop.Design;

/// <summary>The pieces of the design system, for the screens that are written in code.</summary>
internal static class Ui
{
    /// <param name="classes">Separated by spaces. They are the ones of Controls.axaml.</param>
    public static T With<T>(this T control, string classes) where T : StyledElement
    {
        if (classes.Length > 0) control.Classes.AddRange(classes.Split(' '));
        return control;
    }

    /// <summary>Gives a color of the theme, and follows its changes.</summary>
    public static T Paint<T>(this T control, AvaloniaProperty property, string token) where T : Control
    {
        control[!property] = new DynamicResourceExtension(token);
        return control;
    }

    public static T Named<T>(this T control, string name) where T : Control
    {
        AutomationProperties.SetName(control, name);
        return control;
    }

    public static T At<T>(this T control, int column, int row = 0) where T : Control
    {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
        return control;
    }

    public static T Docked<T>(this T control, Dock dock) where T : Control
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    public static TextBlock Text(string text, string classes = "") => new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }.With(classes);

    /// <summary>In one line. If it does not fit, it is cut.</summary>
    public static TextBlock Line(string? text, string classes = "") => new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }.With(classes);

    public static Icon Icon(IconKind kind, string classes = "", double size = 14) => new Icon { Kind = kind, Size = size }.With(classes);

    public static StackPanel Row(double spacing, params ReadOnlySpan<Control> children) => Stack(Orientation.Horizontal, spacing, children);

    public static StackPanel Column(double spacing, params ReadOnlySpan<Control> children) => Stack(Orientation.Vertical, spacing, children);

    private static StackPanel Stack(Orientation orientation, double spacing, ReadOnlySpan<Control> children)
    {
        var panel = new StackPanel { Orientation = orientation, Spacing = spacing };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    /// <summary>What is on the left takes the room that is left by what is on the right.</summary>
    public static DockPanel Spread(Control left, params ReadOnlySpan<Control> right)
    {
        var actions = Row(8, right);
        actions.VerticalAlignment = VerticalAlignment.Center;
        actions.Margin = new(12, 0, 0, 0);
        left.VerticalAlignment = VerticalAlignment.Center;
        return new DockPanel { Children = { actions.Docked(Dock.Right), left } };
    }

    public static Button Button(string text, Action run, IconKind icon = IconKind.None, string classes = "", string name = "")
    {
        var button = new Button().With(classes);
        if (name.Length > 0) button.Name = name;
        button.Content = text.Length == 0 || classes.Contains("sq") || classes.Contains("small") ? Icon(icon) : Label(text, icon);
        if (button.Content is not string) button.Named(text);
        if (button.Content is Icon) ToolTip.SetTip(button, text);
        button.Click += (_, _) => run();
        return button;
    }

    /// <summary>One of the things that a menu can do.</summary>
    /// <param name="note">Why it cannot be done, or something short about it.</param>
    public static MenuItem Item(string text, IconKind icon, Action run, bool isEnabled = true, string note = "", bool isDanger = false)
    {
        var item = new MenuItem { Header = note.Length == 0 ? text : Spread(Line(text), Line(note, "small muted")), Icon = icon == IconKind.None ? null : Icon(icon), IsEnabled = isEnabled };
        item.Named(note.Length == 0 ? text : $"{text} ({note})").Classes.Set("danger", isDanger);
        item.Click += (_, _) => run();
        return item;
    }

    /// <summary>What a button shows, with an icon or without it.</summary>
    public static object Label(string text, IconKind icon)
    {
        if (icon == IconKind.None) return text;
        return Row(8, new Icon { Kind = icon, IsFilled = icon == IconKind.Play }, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
    }

    public static Border Key(string text) => new Border { Child = KeyText(text) }.With("kbd");

    // The fonts draw this one too small.
    private static Control KeyText(string text) => !text.EndsWith('↵') ? new TextBlock { Text = text }
        : text.Length == 1 ? Icon(IconKind.CornerDownLeft, size: 11)
        : Row(4, new TextBlock { Text = text[..^1].TrimEnd() }, Icon(IconKind.CornerDownLeft, size: 11));

    /// <param name="kind">ok, info, warn, bad or nothing.</param>
    public static Border Badge(string text, string kind = "", IconKind icon = IconKind.None)
    {
        var label = new TextBlock { Text = text };
        return new Border { Child = icon == IconKind.None ? label : Row(5, Icon(icon), label) }.With($"badge {kind}".Trim());
    }

    public static Border Note(string kind, IconKind icon, string title, string text = "", params ReadOnlySpan<Control> actions)
    {
        var words = Column(0);
        if (title.Length > 0) words.Children.Add(Text(title, "bold"));
        if (text.Length > 0) words.Children.Add(Text(text).Paint(TextBlock.ForegroundProperty, title.Length > 0 ? "Ink" : "Ink2"));
        var body = new Grid { ColumnDefinitions = new("Auto,*,Auto"), Children = { new Icon { Kind = icon, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 2, 10, 0) }.With(kind == "info" ? "accent" : kind), words.At(1) } };
        if (actions.Length > 0)
        {
            var buttons = Row(8, actions);
            buttons.Margin = new(12, 0, 0, 0);
            body.Children.Add(buttons.At(2));
        }
        return new Border { Child = body }.With($"note {kind}".Trim());
    }

    /// <summary>A control with its name over it.</summary>
    public static StackPanel Field(string label, Control control, string help = "")
    {
        var field = Column(5, Text(label, "bold"), control);
        if (AutomationProperties.GetName(control) is null) control.Named(label);
        if (help.Length > 0) field.Children.Add(Text(help, "small muted"));
        return field;
    }

    /// <summary>A line of the preferences: what it is, what it does and how to change it.</summary>
    public static Border Setting(string title, string text, Control control)
    {
        control.VerticalAlignment = VerticalAlignment.Center;
        if (AutomationProperties.GetName(control) is null) control.Named(title);
        var words = Column(0, Text(title, "bold"));
        if (text.Length > 0) words.Children.Add(Text(text, "muted"));
        words.VerticalAlignment = VerticalAlignment.Center;
        words.MaxWidth = 470;
        words.HorizontalAlignment = HorizontalAlignment.Left;
        return new Border { MinHeight = 58, Padding = new(0, 10), BorderThickness = new(0, 0, 0, 1), Child = new Grid { ColumnDefinitions = new("*,24,Auto"), Children = { words, control.At(2) } } }
            .Paint(Border.BorderBrushProperty, "LineSoft");
    }

    public static ToggleSwitch Switch(bool isOn, Action<bool> changed, bool isEnabled = true)
    {
        var control = new ToggleSwitch { IsChecked = isOn, IsEnabled = isEnabled };
        control.IsCheckedChanged += (_, _) => changed(control.IsChecked == true);
        return control;
    }

    public static CheckBox Check(string text, bool isOn = false, Action<bool>? changed = null)
    {
        var control = new CheckBox { Content = text, IsChecked = isOn };
        if (changed != null) control.IsCheckedChanged += (_, _) => changed(control.IsChecked == true);
        return control;
    }

    public static RadioButton Option(string title, string text, bool isOn, Action chosen)
    {
        var option = new RadioButton { IsChecked = isOn, Content = Column(0, Text(title, "bold").Paint(TextBlock.ForegroundProperty, "Ink"), Text(text, "ink2")), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top }.With("option").Named(title);
        option.IsCheckedChanged += (_, _) => { if (option.IsChecked == true) chosen(); };
        return option;
    }

    public static ComboBox Choice(IReadOnlyList<string> items, int selected, Action<int>? changed = null, string classes = "")
    {
        var box = new ComboBox { ItemsSource = items, SelectedIndex = selected }.With(classes);
        if (changed != null) box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) changed(box.SelectedIndex); };
        return box;
    }

    /// <summary>A few choices that are always visible.</summary>
    public static Border Segmented(string name, IReadOnlyList<string> items, int selected, Action<int> changed) => new Border { Child = Chooser(name, items, selected, changed) }.With("seg");

    public static ListBox Tabs(string name, IReadOnlyList<string> items, int selected, Action<int> changed) => Chooser(name, items, selected, changed).With("sub");

    private static ListBox Chooser(string name, IReadOnlyList<string> items, int selected, Action<int> changed)
    {
        var list = new ListBox { ItemsSource = items, SelectedIndex = selected, SelectionMode = SelectionMode.Single | SelectionMode.AlwaysSelected }.Named(name);
        list.SelectionChanged += (_, _) => { if (list.SelectedIndex >= 0) changed(list.SelectedIndex); };
        return list;
    }

    public static TextBox Search(string placeholder, double width = double.NaN) => new TextBox { PlaceholderText = placeholder, Width = width, InnerLeftContent = InnerIcon(IconKind.Search) }.Named(placeholder);

    public static Control InnerIcon(IconKind kind) => new Icon { Kind = kind, Margin = new(10, 0, 0, 0) }.With("ink2");

    public static Border Card(Control child, double padding = 0) => new Border { Child = child, Padding = new(padding) }.With("card");

    public static Border Section(params ReadOnlySpan<Control> children) => new Border { Child = Column(8, children) }.With("sec");

    /// <summary>Names on the left and values on the right.</summary>
    public static Grid Details(params ReadOnlySpan<(string Name, string Value)> rows)
    {
        var grid = new Grid { ColumnDefinitions = new("Auto,12,*") };
        foreach (var (name, value) in rows)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new(GridLength.Auto));
            var shown = Line(value, "mono");
            shown.HorizontalAlignment = HorizontalAlignment.Right;
            shown.Margin = new(0, 3);
            ToolTip.SetTip(shown, value);
            grid.Children.AddRange([Line(name, "ink2").At(0, row), shown.At(2, row)]);
        }
        return grid;
    }

    /// <summary>What is shown where there is nothing to show.</summary>
    public static StackPanel Empty(string title, string text = "", params ReadOnlySpan<Control> actions)
    {
        var panel = Column(6, new TextBlock { Text = title, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap }.With("bold"));
        panel.MaxWidth = 460;
        panel.HorizontalAlignment = HorizontalAlignment.Center;
        panel.VerticalAlignment = VerticalAlignment.Center;
        panel.Margin = new(20);
        if (text.Length > 0) panel.Children.Add(new TextBlock { Text = text, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap }.With("muted"));
        if (actions.Length > 0)
        {
            var buttons = Row(8, actions);
            buttons.HorizontalAlignment = HorizontalAlignment.Center;
            buttons.Margin = new(0, 10, 0, 0);
            panel.Children.Add(buttons);
        }
        return panel;
    }

    public static ScrollViewer Scroll(Control content, double padding = 0) => new() { Content = padding == 0 ? content : new Border { Padding = new(padding), Child = content }, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

    public static Border Rule() => new Border { Height = 1 }.Paint(Border.BackgroundProperty, "Line");

    /// <summary>A screen reader says the texts of the item, and not the name of its type.</summary>
    public static FuncDataTemplate<T> Template<T>(Func<T, Control> build) where T : class => new((item, _) =>
    {
        if (item == null) return null;
        var control = build(item);
        control.AttachedToVisualTree += (_, _) =>
        {
            if (control.FindAncestorOfType<ListBoxItem>() is { } row) AutomationProperties.SetName(row, string.Join(", ", TextsOf(control)));
        };
        return control;
    });

    private static IEnumerable<string> TextsOf(Control control)
    {
        if (!control.IsVisible) return [];
        if (AutomationProperties.GetName(control) is { Length: > 0 } name) return [name];
        if (control is SqlText { Sql.Length: > 0 } sql) return [sql.Sql];
        if (control is TextBlock { Text: { Length: > 0 } text }) return [text];
        if (control is ContentControl { Content: string { Length: > 0 } content }) return [content];
        return control.GetLogicalChildren().OfType<Control>().SelectMany(TextsOf);
    }
}
