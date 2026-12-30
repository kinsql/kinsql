using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Results;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Shell;

public sealed partial class MainWindow : Window
{
    private static readonly Texts T = Texts.Current;

    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private SqlSession? _session;
    private QueryRun? _run;
    private ResultStore? _store;
    private bool _closing;

    public MainWindow()
    {
        DataContext = T;
        InitializeComponent();
        ProviderBox.ItemsSource = Providers.All;
        ProviderBox.SelectedIndex = 0;
        _refresh.Tick += (_, _) => ShowProgress();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Closing += OnClosing;
    }

    private async void OnConnect(object? sender, RoutedEventArgs e)
    {
        var provider = (DatabaseProvider)ProviderBox.SelectedItem!;
        var port = 0;
        if (!provider.IsFile && (!int.TryParse(PortBox.Text, out port) || port is <= 0 or > 65535))
        {
            StatusText.Text = T.InvalidPort;
            return;
        }
        var settings = new ConnectionSettings
        {
            Host = provider.IsFile ? "" : HostBox.Text?.Trim() ?? "",
            Port = port,
            User = UserBox.Text ?? "",
            Password = PasswordBox.Text ?? "",
            Database = DatabaseBox.Text?.Trim() ?? "",
            Encryption = (Encryption)EncryptionBox.SelectedIndex,
        };
        ConnectForm.IsEnabled = false;
        StatusText.Text = T.Connecting;
        try
        {
            _session = await Task.Run(() => provider.OpenAsync(settings));
            PasswordBox.Text = "";
            ServerText.Text = $"{T.ReadOnly}  ·  {settings}  ·  {_session.ServerVersion}" +
                (provider.IsFile ? "" : $"  ·  {(_session.IsEncrypted ? T.Encrypted : T.NotEncrypted)}");
            StatusText.Text = T.Connected;
            SetConnected(true);
            SqlBox.Focus();
        }
        catch (Exception error)
        {
            StatusText.Text = error is UnsafeServerException { IsTooOld: var old } ? old ? T.ServerTooOld : T.ServerUnsafe : T.CannotConnect(Describe(error));
        }
        finally
        {
            ConnectForm.IsEnabled = true;
        }
    }

    private void OnProviderChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ProviderBox.SelectedItem is not DatabaseProvider provider) return;
        PortBox.Text = provider.DefaultPort.ToString();
        HostBox.IsVisible = PortBox.IsVisible = UserBox.IsVisible = PasswordBox.IsVisible = EncryptionBox.IsVisible = !provider.IsFile;
    }

    private async void OnDisconnect(object? sender, RoutedEventArgs e)
    {
        DisconnectButton.IsEnabled = false;
        await CloseSessionAsync();
        DisconnectButton.IsEnabled = true;
        SetConnected(false);
        StatusText.Text = T.NotConnected;
    }

    private void SetConnected(bool connected)
    {
        ConnectForm.IsVisible = !connected;
        ConnectedBar.IsVisible = connected;
        RunButton.IsEnabled = connected;
    }

    private async void OnRun(object? sender, RoutedEventArgs e)
    {
        if (_session is not { } session || _run != null) return;
        var sql = SqlBox.SelectedText is { Length: > 0 } selected ? selected : SqlBox.Text ?? "";
        QueryRun run;
        try
        {
            run = session.Start(sql);
        }
        catch (QueryRefusedException refused)
        {
            StatusText.Text = T.Refused(refused.Refusal);
            return;
        }

        _run = run;
        RunButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        ShowStore(null);
        _refresh.Start();
        if (await run.Store is { } store) ShowStore(store);
        var outcome = await run.Completion;
        _refresh.Stop();
        _run = null;
        CancelButton.IsEnabled = false;
        RunButton.IsEnabled = _session != null;
        Results.Refresh();

        StatusText.Text = T.Outcome(outcome, T.Rows(_store?.RowCount ?? 0, run.Elapsed), run.Error == null ? "" : Describe(run.Error));
    }

    private void ShowStore(ResultStore? store)
    {
        Results.Store = store;
        _store?.Dispose();
        _store = store;
    }

    private void ShowProgress()
    {
        if (_run is not { } run) return;
        Results.Refresh();
        var rows = _store?.RowCount ?? 0;
        StatusText.Text = CancelButton.IsEnabled ? T.Running(rows, run.Elapsed) : T.Canceling(rows, run.Elapsed);
    }

    private void OnCancel(object? sender, RoutedEventArgs e)
    {
        if (_run is not { } run) return;
        CancelButton.IsEnabled = false;
        ShowProgress();
        // It connects again to stop the server, which can take a moment.
        Task.Run(run.Cancel);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta && ConnectedBar.IsVisible) OnRun(sender, e);
        else if (e.Key == Key.F5) OnRun(sender, e);
        else if (e.Key == Key.Escape && _run != null) OnCancel(sender, e);
        else if (e.Key == Key.Enter && ConnectForm is { IsVisible: true, IsEnabled: true } && ConnectForm.IsKeyboardFocusWithin && e.Source is not Button) OnConnect(sender, e);
        else return;
        e.Handled = true;
    }

    private async Task CloseSessionAsync()
    {
        if (_session is not { } session) return;
        _session = null;
        await Task.Run(async () => await session.DisposeAsync());
        ShowStore(null);
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing || _session == null) return;
        // The server has to be told to stop before the window goes away.
        e.Cancel = true;
        _closing = true;
        Hide();
        await Task.WhenAny(CloseSessionAsync(), Task.Delay(TimeSpan.FromSeconds(5)));
        Close();
    }

    private static string Describe(Exception error)
    {
        var text = error.Message;
        for (var inner = error.InnerException; inner != null; inner = inner.InnerException)
        {
            if (!text.Contains(inner.Message)) text += $" ({inner.Message})";
        }
        return text;
    }
}
