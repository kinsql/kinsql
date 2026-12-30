using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using KinSQL.Core.Connections;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Transfer;

namespace KinSQL.Desktop.Shell;

public sealed partial class MainWindow : Window, IDialogs
{
    private static readonly Texts T = Texts.Current;

    public static readonly FuncValueConverter<string?, string> OneLine = new(text =>
        string.Join(' ', (text ?? "")[..Math.Min(text?.Length ?? 0, 200)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));

    public static readonly FuncValueConverter<HistoryEntry?, string> When = new(entry =>
        entry == null ? "" : $"{entry.Started.LocalDateTime:yyyy-MM-dd HH:mm}  ·  {entry.Connection}  ·  {T.Rows(entry.Rows, entry.Elapsed)}");

    // The editor needs many times the size of the text.
    private const long MaxFile = 100_000_000;

    private readonly MainModel _model;
    private bool _closing;

    public MainWindow() : this(LocalData.DefaultFolder, []) { }

    /// <param name="files">Texts to open, each one in a tab.</param>
    public MainWindow(string folder, IReadOnlyList<string> files, SecretStore? secrets = null)
    {
        InitializeComponent();
        var (data, problem) = OpenData(folder);
        _model = new MainModel(data, secrets ?? SecretStore.ForThisSystem(), this, problem);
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
        if (files.Count > 0) Opened += async (_, _) => { foreach (var file in files) await OpenFileAsync(file); };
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
        if (files is [var file] && file.TryGetLocalPath() is { } path) await OpenFileAsync(path);
    }

    private async Task OpenFileAsync(string path)
    {
        var problem = "";
        try
        {
            if (new FileInfo(path).Length > MaxFile) problem = T.FileTooLarge;
            else _model.OpenText(await File.ReadAllTextAsync(path), Path.GetFileName(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            problem = error.Message;
        }
        if (problem.Length > 0) await ShowAsync(new Dialog(T.OpenFile, Dialog.Text(T.CannotOpenFile(problem)), "OK"));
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

    // Runs when everything is closed and saved.
    private Action? _afterClosing;

    private async void OnAbout(object? sender, RoutedEventArgs e)
    {
        Dialog? dialog = null;
        dialog = new Dialog(T.About, new AboutForm(run =>
        {
            _afterClosing = run;
            dialog!.Close(true);
        }), "OK", width: 640);
        await ShowAsync(dialog);
        if (_afterClosing == null) return;
        Close();
    }

    // What is asked

    public async Task<Profile?> EditProfileAsync(Profile? profile)
    {
        var form = profile == null ? new ConnectionForm() : new ConnectionForm(profile);
        var dialog = new Dialog(profile == null ? T.NewConnection : T.EditConnection, form, T.Save, () => Task.FromResult(form.Problem()), 480);
        return await ShowAsync(dialog) ? form.ToProfile() : null;
    }

    public async Task<bool> AskSecretsAsync(string title, IReadOnlyList<NeededSecret> needed, IReadOnlyDictionary<string, string> known, bool canSave, string problem,
        Func<IReadOnlyDictionary<string, string>, bool, CancellationToken, Task<string?>> attempt)
    {
        var boxes = needed.Select((secret, i) => new TextBox { Name = i == needed.Count - 1 ? "PasswordBox" : $"PasswordBox{i}", PasswordChar = '●', Text = known.GetValueOrDefault(secret.Name, "") }).ToList();
        var save = new CheckBox { Content = T.SavePassword, IsChecked = canSave, IsVisible = canSave };
        var content = new StackPanel { Spacing = 8 };
        for (var i = 0; i < boxes.Count; i++)
        {
            Avalonia.Automation.AutomationProperties.SetName(boxes[i], needed[i].Label);
            content.Children.AddRange([Dialog.Text(needed[i].Label), boxes[i]]);
        }
        content.Children.Add(canSave ? save : Dialog.Text(T.NoStore));
        boxes[0].AttachedToVisualTree += (_, _) => (boxes.FirstOrDefault(box => box.Text is null or "") ?? boxes[0]).Focus();
        using var cancel = new CancellationTokenSource();
        var dialog = new Dialog(title, content, T.Connect,
            () => attempt(needed.Zip(boxes).ToDictionary(pair => pair.First.Name, pair => pair.Second.Text ?? ""), save.IsChecked == true, cancel.Token))
        { Problem = problem };
        var accepted = await ShowAsync(dialog);
        if (!accepted) await cancel.CancelAsync();
        return accepted;
    }

    // A question can be asked while another window is open.
    private readonly Stack<Window> _dialogs = [];

    private async Task<bool> ShowAsync(Dialog dialog)
    {
        var owner = _dialogs.TryPeek(out var last) ? last : this;
        _dialogs.Push(dialog);
        try
        {
            return await dialog.ShowDialog<bool>(owner);
        }
        finally
        {
            _dialogs.Pop();
        }
    }

    public async Task<string?> AskNameAsync(string title, string name)
    {
        var box = new TextBox { Text = name };
        box.AttachedToVisualTree += (_, _) => { box.Focus(); box.SelectAll(); };
        var dialog = new Dialog(title, box, T.Save, () => Task.FromResult(string.IsNullOrWhiteSpace(box.Text) ? T.NameNeeded : null));
        return await ShowAsync(dialog) ? box.Text!.Trim() : null;
    }

    public Task<bool> ConfirmSqlAsync(string question, string sql, string action, bool isDanger)
    {
        var text = new TextBox
        {
            Text = sql,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            MaxHeight = 320,
            FontSize = 12.5,
            FontFamily = this.TryFindResource("CodeFont", out var font) && font is Avalonia.Media.FontFamily family ? family : FontFamily,
        };
        Avalonia.Automation.AutomationProperties.SetName(text, "SQL");
        var content = new StackPanel { Spacing = 10, Children = { Dialog.Text(question), text } };
        return ShowAsync(new Dialog("KinSQL", content, action, width: 640) { IsDanger = isDanger });
    }

    public async Task<ExportChoice?> AskExportAsync(string name, string table)
    {
        var form = new ExportForm(table);
        if (!await ShowAsync(new Dialog(T.Export, form, T.ChooseFile, () => Task.FromResult(form.Problem())))) return null;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T.Export,
            SuggestedFileName = $"{string.Join('_', name.Split(Path.GetInvalidFileNameChars()))}.{form.Extension}",
            DefaultExtension = form.Extension,
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath() is { } path ? form.ToChoice(path) : null;
    }

    public async Task<ImportPolicy?> AskPolicyAsync(string question, bool canUndo, bool isDanger)
    {
        var policy = new PolicyBox(isScript: true, canUndo);
        var content = new StackPanel { Spacing = 10, Children = { Dialog.Text(question), policy } };
        return await ShowAsync(new Dialog("KinSQL", content, T.Run, width: 520) { IsDanger = isDanger }) ? policy.Policy : null;
    }

    public async Task<CsvChoice?> AskCsvAsync(string question, string path, TableInfo table, bool isDanger)
    {
        var form = new CsvForm(question, path, table);
        return await ShowAsync(new Dialog(T.ImportCsv, form, T.Import, () => Task.FromResult(form.Problem()), 640) { IsDanger = isDanger }) ? form.ToChoice() : null;
    }

    public async Task<string?> PickFileAsync(string title, params IReadOnlyList<string> extensions)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            FileTypeFilter = [new(string.Join(", ", extensions)) { Patterns = extensions }, FilePickerFileTypes.All],
        });
        return files is [var file] ? file.TryGetLocalPath() : null;
    }

    public Task<bool> ConfirmAsync(string question, string action) => ShowAsync(new Dialog("KinSQL", Dialog.Text(question), action));

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing) return;
        if (_model.UnsavedWork() is { } work)
        {
            e.Cancel = true;
            if (_dialogs.Count > 0 || !await ConfirmAsync(work, T.CloseAnyway))
            {
                _afterClosing = null;
                return;
            }
        }
        // What is written has to be saved, and the servers told to stop, before the window goes away.
        e.Cancel = true;
        _closing = true;
        Query.SavePlace();
        Hide();
        await _model.CloseAsync();
        _afterClosing?.Invoke();
        Close();
    }
}
