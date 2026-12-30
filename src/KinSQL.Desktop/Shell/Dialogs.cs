using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Shell;

/// <summary>Something to answer, over the window. The rest of the window waits.</summary>
internal sealed class Dialog : UserControl
{
    private readonly TaskCompletionSource<bool> _answer = new();
    private readonly Border _problem = new Border { IsVisible = false }.With("note bad");
    private readonly SelectableTextBlock _problemText = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly Button _accept;
    private readonly Button _back;
    private readonly Func<Task<string?>> _check;
    private readonly Border _icon;
    private readonly TextBlock _subtitle = Ui.Text("", "ink2");
    private readonly StackPanel _extra = Ui.Row(8);
    private readonly ContentControl _tabs = new() { Margin = new(22, 0) };

    /// <param name="check">Runs when it is accepted. If it gives a text, it is shown and the dialog stays. With an empty one it only stays.</param>
    public Dialog(string title, Control content, string accept, Func<Task<string?>>? check = null, double width = 520)
    {
        _check = check ?? (() => Task.FromResult<string?>(null));
        Width = width;
        Title = title;
        Focusable = true;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        Margin = new(20);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        AutomationProperties.SetName(this, title);
        AutomationProperties.SetControlTypeOverride(this, Avalonia.Automation.Peers.AutomationControlType.Window);

        _accept = Ui.Button(accept, () => _ = AcceptAsync(), classes: "primary", name: "AcceptButton");
        _back = Ui.Button(Texts.Current.GoBack, () => Close(false), classes: "ghost", name: "GoBackButton");
        _accept.Height = _back.Height = 35;
        _problem.Child = _problemText;
        _icon = new Border { Width = 38, Height = 38, CornerRadius = new(5), Margin = new(0, 0, 11, 0) };
        ShowIcon();
        _subtitle.IsVisible = false;
        var words = Ui.Column(0, Ui.Text(title, "title"), _subtitle);
        words.VerticalAlignment = VerticalAlignment.Center;
        var close = Ui.Button(Texts.Current.Close, () => Close(false), IconKind.X, "ghost small");
        close.VerticalAlignment = VerticalAlignment.Top;
        var header = new Grid { ColumnDefinitions = new("Auto,*,Auto"), Margin = new(22, 20, 22, 14), Children = { _icon, words.At(1), close.At(2) } };
        var foot = new Border { Padding = new(22, 13), BorderThickness = new(0, 1, 0, 0), CornerRadius = new(0, 0, 10, 10), Child = Ui.Spread(_extra, _back, _accept) }
            .Paint(Border.BackgroundProperty, "SurfaceSubtle").Paint(Border.BorderBrushProperty, "Line");
        var body = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = new Border { Padding = new(22, 4, 22, 18), Child = Ui.Column(15, content, _problem) } };
        _tabs.PropertyChanged += (_, e) => { if (e.Property == ContentControl.ContentProperty) ((Border)body.Content).Padding = new(22, 18); };
        Content = new Border
        {
            CornerRadius = new(10),
            BorderThickness = new(1),
            ClipToBounds = false,
            Child = new DockPanel { Children = { header.Docked(Dock.Top), _tabs.Docked(Dock.Top), foot.Docked(Dock.Bottom), body } },
        }.Paint(Border.BackgroundProperty, "Surface").Paint(Border.BorderBrushProperty, "Line").Paint(Border.BoxShadowProperty, "Shadow");
    }

    public string Title { get; }
    public Task<bool> Answer => _answer.Task;

    /// <summary>What went wrong before it was opened.</summary>
    public string Problem
    {
        init
        {
            _problemText.Text = value;
            _problem.IsVisible = value.Length > 0;
        }
    }

    public string Subtitle
    {
        set
        {
            _subtitle.Text = value;
            _subtitle.IsVisible = value.Length > 0;
        }
    }

    public IconKind Icon
    {
        init
        {
            _kind = value;
            ShowIcon();
        }
    }

    private IconKind _kind = IconKind.Database;
    private string _tone = "accent";

    private void ShowIcon()
    {
        // Something to be careful with looks like it, unless it has its own icon.
        _icon.Child = Ui.Icon(_tone != "accent" && _kind == IconKind.Database ? IconKind.TriangleAlert : _kind, _tone, 17);
        _icon.Paint(Border.BackgroundProperty, _tone == "bad" ? "DangerSoft" : _tone == "warn" ? "WarningSoft" : "AccentSoft");
    }

    /// <summary>The key Enter does not accept it, so it cannot be done without looking.</summary>
    public bool IsDanger
    {
        get;
        init
        {
            field = value;
            if (!value) return;
            _accept.Classes.Remove("primary");
            _accept.Classes.Add("danger");
            Tone("bad");
        }
    }

    /// <summary>What accepts it now is something to be careful with, so the key Enter is not enough.</summary>
    public bool NeedsClick
    {
        get;
        set
        {
            field = value;
            _accept.Classes.Set("danger", value);
            _accept.Classes.Set("primary", !value);
        }
    }

    /// <summary>Something to look at before going on.</summary>
    public bool IsWarning { init { if (value) Tone("warn"); } }

    private void Tone(string tone)
    {
        _tone = tone;
        ShowIcon();
    }

    /// <summary>It only says something, so there is nothing to go back from.</summary>
    public bool IsNotice { init => _back.IsVisible = !value; }

    public string Back { init => _back.Content = value; }

    /// <summary>What accepts it, when it depends on what is written in it.</summary>
    public string Accept { set => _accept.Content = value; }
    public bool CanAccept { set => _accept.IsEnabled = _canAccept = value; }
    private bool _canAccept = true;

    public Control Tabs { init => _tabs.Content = value; }

    /// <summary>Other things that can be done, on the left.</summary>
    public IReadOnlyList<Control> Extra
    {
        init
        {
            foreach (var control in value)
            {
                control.Height = 35;
                _extra.Children.Add(control);
            }
        }
    }

    /// <summary>Shows what is missing. With nothing, what was shown goes away.</summary>
    public void Say(string problem)
    {
        _problemText.Text = problem;
        _problem.IsVisible = problem.Length > 0;
    }

    public void Close(bool answer) => _answer.TrySetResult(answer);

    /// <summary>Puts the keyboard in the first field, or in the button that goes back if it is something to be careful with.</summary>
    public void Start()
    {
        if (IsKeyboardFocusWithin) return;
        var first = IsDanger ? null : Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(this).OfType<TextBox>().FirstOrDefault(box => box is { IsEffectivelyVisible: true, IsReadOnly: false });
        ((Control?)first ?? (IsDanger ? _back : _accept)).Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        if (e.Key == Key.Escape) Close(false);
        else if (e.Key == Key.Enter && !IsDanger && !NeedsClick && _accept.IsVisible) _ = AcceptAsync();
        else return;
        e.Handled = true;
    }

    private async Task AcceptAsync()
    {
        if (!_accept.IsEnabled) return;
        _accept.IsEnabled = false;
        _problem.IsVisible = false;
        string? problem;
        try
        {
            problem = await _check();
        }
        finally
        {
            _accept.IsEnabled = _canAccept;
        }
        _problemText.Text = problem;
        _problem.IsVisible = problem is { Length: > 0 };
        if (problem == null) Close(true);
    }

    public static TextBlock Text(string text) => Ui.Text(text);
}
