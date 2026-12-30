using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Shell;

/// <summary>A small window with something to answer and two buttons.</summary>
internal sealed class Dialog : Window
{
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#D64545")), IsVisible = false };
    private readonly Button _accept;
    private readonly Func<Task<string?>> _check;

    /// <param name="check">Runs when it is accepted. If it gives a text, it is shown and the window stays.</param>
    public Dialog(string title, Control content, string accept, Func<Task<string?>>? check = null, double width = 420)
    {
        _check = check ?? (() => Task.FromResult<string?>(null));
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        CanResize = CanMinimize = CanMaximize = ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _accept = new Button { Name = "AcceptButton", Content = accept, IsDefault = true, Classes = { "accent" } };
        var cancel = new Button { Name = "GoBackButton", Content = Texts.Current.GoBack, IsCancel = true };
        _accept.Click += async (_, _) => await AcceptAsync();
        cancel.Click += (_, _) => Close(false);
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 14,
            Children =
            {
                new ScrollViewer { Content = content, MaxHeight = 560 },
                _problem,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, _accept } },
            },
        };
    }

    /// <summary>What went wrong before it was opened.</summary>
    public string Problem
    {
        init
        {
            _problem.Text = value;
            _problem.IsVisible = value.Length > 0;
        }
    }

    /// <summary>The key Enter does not accept it, so it cannot be done without looking.</summary>
    public bool IsDanger
    {
        init
        {
            if (!value) return;
            _accept.IsDefault = false;
            _accept.Classes.Remove("accent");
            _accept.Classes.Add("danger");
        }
    }

    private async Task AcceptAsync()
    {
        if (!_accept.IsEnabled) return;
        _accept.IsEnabled = false;
        _problem.IsVisible = false;
        try
        {
            _problem.Text = await _check();
        }
        finally
        {
            _accept.IsEnabled = true;
        }
        _problem.IsVisible = _problem.Text is { Length: > 0 };
        if (!_problem.IsVisible) Close(true);
    }

    public static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
