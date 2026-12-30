using Avalonia.Controls;
using Avalonia.Platform;
using AvaloniaEdit;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Shell;

/// <summary>The version, its licenses and a button to look for a later one.</summary>
internal sealed class AboutForm : StackPanel
{
    private static readonly Texts T = Texts.Current;

    private readonly Updates _updates = new();
    private readonly TextBlock _state = Dialog.Text("");
    private readonly Button _action = new() { Name = "UpdateButton", Content = T.FindUpdate };
    private readonly CancellationTokenSource _cancel = new();
    private Func<Task> _next;

    /// <param name="restart">Closes the application, if the user does not want to keep it open, after running what it is given.</param>
    public AboutForm(Action<Action> restart)
    {
        Spacing = 10;
        _next = FindAsync;
        _action.IsEnabled = _updates.IsInstalled;
        _state.Text = _updates.IsInstalled ? T.UpdateNote : T.NotInstalled(Updates.Repository);
        _action.Click += async (_, _) =>
        {
            _action.IsEnabled = false;
            try
            {
                await _next();
            }
            catch (OperationCanceledException) when (_cancel.IsCancellationRequested)
            {
                // The window was closed.
            }
            catch (Exception error)
            {
                _state.Text = T.UpdateFailed(Errors.Describe(error));
            }
            _action.IsEnabled = true;
        };
        DetachedFromVisualTree += (_, _) => _cancel.Cancel();
        var licenses = new TextEditor { IsReadOnly = true, Height = 260, FontSize = 12, Text = ReadLicenses() };
        Avalonia.Automation.AutomationProperties.SetName(licenses, T.Licenses);
        Children.AddRange([
            new TextBlock { Text = $"KinSQL {Updates.Version}", FontSize = 18, FontWeight = Avalonia.Media.FontWeight.SemiBold },
            Dialog.Text(T.AboutText), _state, _action, Dialog.Text(T.Licenses), licenses]);

        async Task FindAsync()
        {
            _state.Text = T.FindingUpdate;
            if (await _updates.FindAsync() is not { } version)
            {
                _state.Text = T.IsLastVersion;
                return;
            }
            _state.Text = T.UpdateFound(version);
            _action.Content = T.DownloadUpdate;
            _next = DownloadAsync;
        }

        async Task DownloadAsync()
        {
            await _updates.DownloadAsync(percent => Avalonia.Threading.Dispatcher.UIThread.Post(() => _state.Text = T.DownloadingUpdate(percent)), _cancel.Token);
            _state.Text = T.UpdateReady;
            _action.Content = T.RestartNow;
            _next = () =>
            {
                restart(_updates.ApplyAfterClosing);
                return Task.CompletedTask;
            };
        }
    }

    private static string ReadLicenses()
    {
        var text = new System.Text.StringBuilder();
        foreach (var name in (string[])["LICENSE", "THIRD-PARTY-LICENSES.txt"])
        {
            using var reader = new StreamReader(AssetLoader.Open(new Uri($"avares://KinSQL/{name}")));
            text.AppendLine(reader.ReadToEnd());
        }
        return text.ToString();
    }
}
