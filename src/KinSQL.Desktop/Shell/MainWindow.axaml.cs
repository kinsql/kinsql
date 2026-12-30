using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Shell;

public sealed partial class MainWindow : Window, IDialogs
{
    private static readonly Texts T = Texts.Current;

    public static readonly FuncValueConverter<string?, string> OneLine = new(text =>
        string.Join(' ', (text ?? "")[..Math.Min(text?.Length ?? 0, 200)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));

    public static readonly FuncValueConverter<HistoryEntry?, string> When = new(entry =>
        entry == null ? "" : $"{entry.Started.LocalDateTime:yyyy-MM-dd HH:mm}  ·  {entry.Connection}  ·  {T.Rows(entry.Rows, entry.Elapsed)}");

    private readonly MainModel _model;
    private bool _closing;

    public MainWindow() : this(LocalData.DefaultFolder) { }

    public MainWindow(string folder)
    {
        InitializeComponent();
        var (data, problem) = OpenData(folder);
        _model = new MainModel(data, this, problem);
        Query.Model = _model;
        DataContext = _model;
        Query.IsVisible = !_model.HasNoTabs;
        _model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainModel.SelectedTab)) return;
            Query.IsVisible = _model.SelectedTab != null;
            Dispatcher.UIThread.Post(Query.FocusEditor, DispatcherPriority.Loaded);
        };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Closing += OnClosing;
    }

    internal MainModel Model => _model;

    private static (LocalData?, string) OpenData(string folder)
    {
        try
        {
            var data = new LocalData(folder);
            return (data, data.OwnsTabs ? "" : T.OtherWindow);
        }
        catch (NewerDataException)
        {
            return (null, T.NewerData);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // What is there is not deleted: somebody may be able to recover it.
            return (null, T.CannotUseData(error.Message));
        }
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.Enter when control && shift: Query.RunAll(); break;
            case Key.Enter when control: Query.Run(); break;
            case Key.F5 when Query.IsKeyboardFocusWithin: Query.Run(); break;
            case Key.T or Key.N when control: _model.NewTabCommand.Execute(null); break;
            case Key.W when control: _model.CloseTabCommand.Execute(null); break;
            case Key.S when control: _model.SaveQueryCommand.Execute(null); break;
            case Key.O when control: _ = OpenFileAsync(); break;
            case Key.F when control && _model.SelectedTab != null: Query.OpenFind(); break;
            case Key.Tab when control && _model.Tabs.Count > 1:
                var next = _model.Tabs.IndexOf(_model.SelectedTab!) + (shift ? -1 : 1);
                _model.SelectedTab = _model.Tabs[(next + _model.Tabs.Count) % _model.Tabs.Count];
                break;
            case Key.Escape when Query.CloseFind(): break;
            case Key.Escape when _model.SelectedTab is { } tab && tab.CancelCommand.CanExecute(null): tab.CancelCommand.Execute(null); break;
            default: return;
        }
        e.Handled = true;
    }

    private async Task OpenFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = T.OpenFile,
            FileTypeFilter = [new("SQL") { Patterns = ["*.sql", "*.txt"] }, FilePickerFileTypes.All],
        });
        if (files is not [var file]) return;
        try
        {
            await using var stream = await file.OpenReadAsync();
            using var reader = new StreamReader(stream);
            var text = await reader.ReadToEndAsync();
            _model.Open(_model.SelectedTab?.Connection, _model.SelectedTab?.Schema ?? "", text, file.Name);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            await new Dialog(T.OpenFile, Dialog.Text(T.CannotOpenFile(error.Message)), "OK").ShowDialog<bool>(this);
        }
    }

    private void OnSideChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && HistoryTab.IsSelected && e.Source == Side) _ = _model.ReadHistoryAsync();
    }

    private void OnTabClose(object? sender, RoutedEventArgs e) => _model.CloseTabCommand.Execute((sender as Control)?.DataContext as QueryTab);

    private void OnTabReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Middle && (e.Source as Control)?.DataContext is QueryTab tab) _model.CloseTabCommand.Execute(tab);
    }

    private void OnSavedOpened(object? sender, TappedEventArgs e) => OpenSaved();
    private void OnHistoryOpened(object? sender, TappedEventArgs e) => OpenHistory();

    private void OpenSaved()
    {
        if (SavedList.SelectedItem is SavedQuery query) _model.OpenSaved(query);
    }

    private void OpenHistory()
    {
        if (HistoryList.SelectedItem is HistoryEntry entry) _model.OpenHistory(entry);
    }

    private void OnSavedKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OpenSaved();
        else if (e.Key == Key.Delete && SavedList.SelectedItem is SavedQuery query) _ = _model.DeleteSavedAsync(query);
    }

    private void OnHistoryKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OpenHistory();
    }

    // What is asked

    public async Task<Profile?> EditProfileAsync(Profile? profile)
    {
        var form = profile == null ? new ConnectionForm() : new ConnectionForm(profile);
        var dialog = new Dialog(profile == null ? T.NewConnection : T.EditConnection, form, T.Save, () => Task.FromResult(form.Problem()), 480);
        return await dialog.ShowDialog<bool>(this) ? form.ToProfile() : null;
    }

    public async Task<bool> ConnectAsync(Connection connection)
    {
        if (!connection.NeedsPassword)
        {
            await connection.ConnectAsync("");
            return true;
        }
        var password = new TextBox { PasswordChar = '●', PlaceholderText = T.Password };
        password.AttachedToVisualTree += (_, _) => password.Focus();
        var content = new StackPanel { Spacing = 10, Children = { Dialog.Text($"{connection.Profile.User}@{connection.Profile.Host}:{connection.Profile.Port}"), password } };
        using var cancel = new CancellationTokenSource();
        var dialog = new Dialog(T.ConnectTo(connection.Name), content, T.Connect, async () =>
        {
            try
            {
                await connection.ConnectAsync(password.Text ?? "", cancel.Token);
                return null;
            }
            catch (Exception error)
            {
                return T.CannotConnect(Errors.Describe(error));
            }
        });
        var accepted = await dialog.ShowDialog<bool>(this);
        if (!accepted) await cancel.CancelAsync();
        return accepted;
    }

    public async Task<string?> AskNameAsync(string title, string name)
    {
        var box = new TextBox { Text = name };
        box.AttachedToVisualTree += (_, _) => { box.Focus(); box.SelectAll(); };
        var dialog = new Dialog(title, box, T.Save, () => Task.FromResult(string.IsNullOrWhiteSpace(box.Text) ? T.NameNeeded : null));
        return await dialog.ShowDialog<bool>(this) ? box.Text!.Trim() : null;
    }

    public Task<bool> ConfirmAsync(string question, string action) => new Dialog("KinSQL", Dialog.Text(question), action).ShowDialog<bool>(this);

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing) return;
        // What is written has to be saved, and the servers told to stop, before the window goes away.
        e.Cancel = true;
        _closing = true;
        Query.SavePlace();
        Hide();
        await _model.CloseAsync();
        Close();
    }
}
