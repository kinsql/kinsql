using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Layout;
using KinSQL.Core.Backups;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Tables;

namespace KinSQL.Desktop.Tools;

/// <summary>Copies a database to a file and restores it. What is here is only a list: the files are of the user.</summary>
internal sealed class BackupsPage : ToolPage
{
    private sealed record Copy(BackupEntry Entry, long? Bytes)
    {
        public bool IsMissing => Bytes == null;
        public bool IsChanged => Bytes is { } now && now != Entry.Bytes;
    }

    private readonly TablesBox _tables;
    private readonly TextBox _place = new TextBox { Name = "CopyPlace" }.With("mono").Named(T.SaveIn);
    private readonly TextBlock _formatHelp = Ui.Text("", "small muted");
    private readonly CheckBox _routines;
    private readonly SelectableTextBlock _command = new SelectableTextBlock { Name = "CopyCommand", TextWrapping = Avalonia.Media.TextWrapping.Wrap }.With("mono");
    private readonly StackPanel _commandPart;
    private readonly ContentControl _program = new();
    private readonly Button _create, _stop, _restore;
    private readonly TextBlock _progress = Ui.Line("", "ink2");
    private readonly DataList<Copy> _list;
    private readonly ContentControl _noCopies = new();
    private readonly Control _page;
    private readonly IReadOnlyList<BackupFormat> _formats;
    private BackupContent _content;
    private BackupFormat _format;
    private BackupProgram? _maker, _reader;
    private ConnectionSettings? _settings;
    private CancellationTokenSource? _running;
    private string _proposed = "";
    private bool _hasLooked;

    public BackupsPage(PageTab tab, MainWindow window) : base(tab, window, T.Page(PageKind.Backups), saysWhen: false)
    {
        var maker = Maker;
        _formats = maker.Formats;
        _format = _formats[0];
        _restore = Ui.Button(T.RestoreFromFile, () => _ = PickAsync(), IconKind.RotateCcw, name: "RestoreFileButton");
        Actions.Children.AddRange([new ModeButton(tab, window), _restore]);
        _tables = new(ShowCommand);
        _routines = Ui.Check(T.WithRoutines, true, _ => ShowCommand());
        _create = Ui.Button(T.CreateCopy, () => _ = CreateAsync(), IconKind.Archive, "primary", "CreateCopyButton");
        _stop = Ui.Button(T.Stop, () => _running?.Cancel(), IconKind.CircleStop, "quiet", "StopCopyButton");
        _place.TextChanged += (_, _) => ShowCommand();

        var content = Ui.Segmented(T.CopyContent, [T.CopyAll, T.CopyStructure, T.CopyData], 0, at =>
        {
            _content = (BackupContent)at;
            ShowCommand();
        });
        content.HorizontalAlignment = HorizontalAlignment.Left;
        var format = Ui.Choice([.. _formats.Select(NameOf)], 0, at =>
        {
            _format = _formats[at];
            if (_place.Text is { Length: > 0 } path) _place.Text = Path.ChangeExtension(path, ExtensionOf(_format));
            ShowCommand();
        }).Named(T.CopyFormat);
        (format.Name, format.HorizontalAlignment, format.IsEnabled) = ("CopyFormat", HorizontalAlignment.Stretch, _formats.Count > 1);
        var fields = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 12 };
        if (maker.HasParts) fields.Children.Add(Ui.Field(T.CopyContent, content));
        fields.Children.Add(Ui.Column(5, Ui.Field(T.CopyFormat, format), _formatHelp).At(fields.Children.Count));
        if (maker.HasParts)
        {
            var part = Ui.Column(7, Ui.Field(T.CopyTables, _tables));
            if (maker.HasRoutines) part.Children.Add(_routines);
            fields.Children.Add(part.At(2));
        }
        // In a small window, the first one goes above the others.
        if (maker.HasParts) fields.SizeChanged += (_, e) =>
        {
            var isNarrow = e.NewSize.Width < 620;
            if (fields.RowDefinitions.Count == 2 == isNarrow) return;
            fields.RowDefinitions = isNarrow ? new("Auto,Auto") : [];
            fields.ColumnDefinitions = new(isNarrow ? "*,*" : "*,*,*");
            fields.RowSpacing = isNarrow ? 12 : 0;
            Grid.SetColumnSpan(fields.Children[0], isNarrow ? 2 : 1);
            for (var i = 1; i < 3; i++)
            {
                Grid.SetRow(fields.Children[i], isNarrow ? 1 : 0);
                Grid.SetColumn(fields.Children[i], isNarrow ? i - 1 : i);
            }
        };
        var choose = Ui.Button(T.ChooseWord, () => _ = ChoosePlaceAsync(), name: "ChoosePlaceButton");
        var where = Ui.Field(T.SaveIn, new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { _place, choose.At(1) } });
        _commandPart = Ui.Column(5, Ui.Line(T.EqualCommand, "small muted"), new Border { Child = _command }.With("code"));
        _commandPart.IsVisible = maker.Programs(false).Count > 0;
        var foot = Ui.Spread(_program, _progress, _stop, _create);
        var form = Ui.Card(new Border { Padding = new(16, 14), Child = Ui.Column(14, Ui.Line(T.NewCopy, "section"), fields, where, _commandPart, foot) });

        _list = new(T.CopiesMade,
        [
            new(T.FileWord, "*", copy => Tip(Path.GetFileName(copy.Entry.Path), "mono", copy.Entry.Path)),
            new(T.DateWord, "176", copy => Ui.Line(T.Moment(copy.Entry.Created), "mono ink2")),
            new(T.CopyContent, "104", copy => Ui.Line(NameOf(copy.Entry.Content))),
            new(T.SizeWord, "92", copy => Ui.Line(T.Measure(copy.Entry.Bytes), "mono"), true),
            new(T.State, "136", StateOf),
            new("", "120", ActionOf),
        ], "mid");
        _list.List.Name = "Copies";
        var made = Ui.Card(new DockPanel
        {
            Children =
            {
                new Border { Padding = new(14, 12), Child = Ui.Column(0, Ui.Line(T.CopiesMade, "section"), Ui.Line(T.CopiesMadeText, "muted")) }.Docked(Dock.Top),
                _noCopies.Docked(Dock.Bottom),
                _list,
            },
        });
        made.ClipToBounds = true;
        _page = Ui.Scroll(Ui.Column(14, form, made), 20);
        tab.Follow(tab.Connection!, ShowState);
        ShowState();
    }

    private BackupMaker Maker => Connection.Provider.Backups;
    private bool IsRunning => _running != null;

    /// <summary>In MySQL a database is a schema. In the others, the copy is of the one of the connection.</summary>
    protected override bool HasSchema => Connection.Provider.Id == "mysql";
    private string Database => HasSchema ? Schema : _settings?.Database is { Length: > 0 } name ? name : Connection.Profile.User;

    private static string NameOf(BackupFormat format) => format switch { BackupFormat.Dump => T.FormatDump, BackupFormat.Sql => T.CopyFormatSql, _ => T.FormatFile };
    private static string ExtensionOf(BackupFormat format) => format switch { BackupFormat.Dump => "dump", BackupFormat.Sql => "sql", _ => "db" };
    private static string NameOf(string content) => content switch { nameof(BackupContent.Structure) => T.CopyStructure, nameof(BackupContent.Data) => T.CopyData, _ => T.CopyAll };

    private static TextBlock Tip(string text, string classes, string tip)
    {
        var line = Ui.Line(text, classes);
        ToolTip.SetTip(line, tip);
        return line;
    }

    // What there is

    public override void Shown()
    {
        base.Shown();
        // Another table can be asked for when the page is already open.
        if (_hasLooked) ChoosePart();
    }

    private void ChoosePart()
    {
        if (Tab.Part.Split('\0') is not [var schema, var name]) return;
        Tab.Part = "";
        _tables.Choose([new(schema, name, ObjectKind.Table)]);
    }

    protected override async Task ReadAsync(SqlSession session, CancellationToken cancel)
    {
        var maker = Maker;
        _settings = await Connection.SettingsAsync("", false, cancel);
        if (Body == null)
        {
            Body = _page;
            _program.Content = Ui.Line(T.LooksForProgram, "muted");
        }
        ProposePlace();
        if (maker.HasParts)
        {
            var schemas = HasSchema ? [Schema] : await session.ListSchemasAsync(cancel);
            var tables = new List<SchemaObject>();
            foreach (var schema in schemas.Where(schema => HasSchema || !(schema.StartsWith("pg_", StringComparison.Ordinal) || schema == "information_schema")))
                tables.AddRange((await Ask(() => session.ListObjectsAsync(schema, cancel))).Where(item => item.Kind == ObjectKind.Table));
            _tables.Show(tables);
        }
        await FindAsync(session.ServerVersion, cancel);
        _hasLooked = true;
        ChoosePart();
        await ShowCopiesAsync();
        ShowState();
    }

    private async Task FindAsync(string server, CancellationToken cancel)
    {
        var maker = Maker;
        var folder = Window.Model.Settings.ProgramFolder;
        async Task<BackupProgram?> Find(bool restores) => maker.Programs(restores) is { Count: > 0 } names
            ? maker.Choose(await Ask(() => ToolProcess.FindAsync(names, folder, maker.UsualFolders, cancel)), server) : null;
        (_maker, _reader) = (await Find(false), await Find(true));
        var names = maker.Programs(false);
        _program.Content = names.Count == 0 ? Info(T.UsesNoProgram)
            : _maker != null ? Tipped(Info(T.UsesProgram(_maker.ToString())), _maker.Path)
            : Ui.Note("warn", IconKind.TriangleAlert, T.NoProgram(string.Join(" / ", names)), T.NoProgramText(server), Ui.Button(T.ChooseProgramFolder, () => _ = ChooseProgramAsync(), name: "ChooseProgramButton"));

        static Control Info(string text) => Ui.Row(8, Ui.Icon(IconKind.Info, "ink2"), Ui.Line(text, "ink2"));

        static Control Tipped(Control control, string tip)
        {
            ToolTip.SetTip(control, tip);
            return control;
        }
    }

    private async Task ChooseProgramAsync()
    {
        if (await Window.PickFolderAsync(T.ChooseProgramFolder) is not { } folder) return;
        Window.Model.Settings.ProgramFolder = folder;
        await RefreshAsync();
    }

    private async Task ShowCopiesAsync()
    {
        var entries = await Window.Model.ReadBackupsAsync(Connection.Profile.Id);
        // A folder of the network can take its time.
        var copies = await Task.Run(() => entries.Select(entry => new Copy(entry, new FileInfo(entry.Path) is { Exists: true } file ? file.Length : null)).ToList());
        _list.Show(copies, copy => copy.Entry.Id);
        _list.IsVisible = copies.Count > 0;
        _noCopies.Content = copies.Count > 0 ? null : new Border { Padding = new(14, 6, 14, 16), Child = Ui.Text(T.NoCopies, "muted") };
    }

    private static Border StateOf(Copy copy)
    {
        var badge = copy.IsMissing ? Ui.Badge(T.CopyMissing, "warn") : copy.IsChanged ? Ui.Badge(T.CopyChanged, "warn") : Ui.Badge(T.CopyComplete, "ok");
        badge.HorizontalAlignment = HorizontalAlignment.Left;
        if (copy.IsChanged) ToolTip.SetTip(badge, T.CopyChangedText);
        return badge;
    }

    private Button ActionOf(Copy copy)
    {
        var button = copy.IsMissing
            ? Ui.Button(T.LocateWord, () => _ = LocateAsync(copy.Entry), classes: "link", name: "LocateButton")
            : Ui.Button(T.RestoreWord, () => _ = RestoreAsync(copy.Entry.Path), classes: "link", name: "RestoreButton");
        button.Tag = copy;
        return button;
    }

    private void ShowState()
    {
        var canRestore = Connection.CanWrite && !IsRunning;
        _restore.IsEnabled = canRestore;
        ToolTip.SetTip(_restore, Connection.CanWrite ? null : T.RestoreNeedsWriting);
        ToolTip.SetShowOnDisabled(_restore, true);
        _progress.IsVisible = _stop.IsVisible = IsRunning;
        _create.IsVisible = !IsRunning;
        ShowCommand();
    }

    // The copy

    private void ProposePlace()
    {
        // What the user wrote stays.
        if ((_place.Text ?? "") != _proposed) return;
        var folder = Window.Model.Settings.BackupFolder;
        if (!Directory.Exists(folder)) folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var name = Connection.Provider.IsFile ? Path.GetFileNameWithoutExtension(Connection.Profile.Database) : Database;
        name = string.Join('_', $"{name}-{DateTime.Now:yyyy-MM-dd}".Split(Path.GetInvalidFileNameChars()));
        var path = Path.Combine(folder, $"{name}.{ExtensionOf(_format)}");
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name}-{i}.{ExtensionOf(_format)}");
        _place.Text = _proposed = path;
    }

    private async Task ChoosePlaceAsync()
    {
        if (await Window.PickPlaceAsync(T.SaveIn, _place.Text ?? "") is { } path) _place.Text = path;
    }

    private BackupRequest? Request()
    {
        var path = (_place.Text ?? "").Trim();
        if (!Path.IsPathFullyQualified(path) || Path.GetFileName(path).Length == 0) return null;
        return new(path, _content, _format, Database, _tables.Chosen) { HasRoutines = _routines.IsChecked == true };
    }

    private void ShowCommand()
    {
        _formatHelp.Text = _format switch { BackupFormat.Dump => T.FormatDumpHelp, BackupFormat.Sql => T.FormatSqlHelp, _ => T.FormatFileHelp };
        var hasProgram = _maker != null || Maker.Programs(false).Count == 0;
        var request = _settings == null ? null : Request();
        _create.IsEnabled = request != null && hasProgram && _hasLooked;
        _routines.IsEnabled = _content != BackupContent.Data && _tables.Chosen.Count == 0;
        if (_settings == null || request == null) return;
        // Without the program it is still useful, for another computer.
        var program = _maker ?? new BackupProgram(Maker.Programs(false).FirstOrDefault() ?? "", Maker.Programs(false).FirstOrDefault() ?? "", new(99, 0), Connection.ServerVersion.StartsWith("MariaDB", StringComparison.Ordinal));
        _command.Text = string.Join(' ', new[] { program.Name }.Concat(Maker.Arguments(request, _settings, program)).Select(Quote));

        static string Quote(string argument) => argument.Length > 0 && !argument.AsSpan().ContainsAny(" \"'&|<>()$`;*?") ? argument : $"\"{argument.Replace("\"", "\\\"")}\"";
    }

    private async Task CreateAsync()
    {
        if (IsRunning || Request() is not { } request) return;
        if (!Directory.Exists(Path.GetDirectoryName(request.Path)))
        {
            Say("bad", T.CopyFailed, T.CopyNeedsPlace);
            return;
        }
        if (File.Exists(request.Path) && !await Window.ConfirmAsync(T.CopyExists(Path.GetFileName(request.Path)), T.ReplaceFile)) return;
        var clock = Stopwatch.StartNew();
        await RunAsync(async cancel =>
        {
            // It is asked again, because the tunnel can have another port.
            var settings = await Connection.SettingsAsync("", false, cancel);
            _progress.Text = T.CopyingNow(T.Measure(0));
            // It is made here, so that it comes back to the window.
            var written = new Progress<long>(bytes => _progress.Text = T.CopyingNow(T.Measure(bytes)));
            var warnings = await Ask(() => Maker.CreateAsync(request, settings, _maker, _reader, written, cancel));
            var bytes = new FileInfo(request.Path).Length;
            Window.Model.Settings.BackupFolder = Path.GetDirectoryName(request.Path)!;
            await Window.Model.KeepAsync(new(Guid.NewGuid().ToString("N"), Connection.Profile.Id, request.Database, request.Path, request.Content.ToString(), DateTimeOffset.Now, bytes));
            var done = T.CopyDone(Path.GetFileName(request.Path), T.Measure(bytes), clock.Elapsed);
            if (warnings.Length > 0) Say("warn", done, $"{T.CopyWarnings}: {warnings}");
            else Say("ok", done);
            _proposed = _place.Text ?? "";
            ProposePlace();
        }, T.CopyFailed, () => Say("info", T.CopyCanceled));
    }

    /// <summary>One thing at a time, that can be stopped.</summary>
    private async Task RunAsync(Func<CancellationToken, Task> work, string failed, Action stopped)
    {
        using var stop = _running = CancellationTokenSource.CreateLinkedTokenSource(Tab.Closed.Token);
        Tab.Keep(T.RunningQuestion(Tab.Title));
        ShowState();
        try
        {
            await work(stop.Token);
        }
        catch (Exception) when (Tab.Closed.IsCancellationRequested)
        {
            // Nobody sees it any more.
        }
        catch (OperationCanceledException)
        {
            stopped();
        }
        catch (Exception error)
        {
            var profile = Connection.Profile;
            var isAboutTrust = profile.Encryption is Encryption.Verified or Encryption.Authority && profile.Options.AuthorityFile.Length == 0 && !Connection.Provider.IsFile;
            var text = error is BackupFailedException ? error.Message : Errors.Describe(error);
            Say("bad", failed, isAboutTrust ? $"{text}\n{T.AuthorityNeeded}" : text);
        }
        finally
        {
            _running = null;
            Tab.Keep(null);
            ShowState();
            await ShowCopiesAsync();
        }
    }

    private async Task LocateAsync(BackupEntry entry)
    {
        if (await Window.PickFileAsync(Path.GetFileName(entry.Path), $"*{Path.GetExtension(entry.Path)}") is not { } path) return;
        await Window.Model.KeepAsync(entry with { Path = path });
        await ShowCopiesAsync();
    }

    // The way back

    private async Task PickAsync()
    {
        if (await Window.PickFileAsync(T.RestoreFromFile, [.. _formats.Select(format => $"*.{ExtensionOf(format)}")]) is { } path) await RestoreAsync(path);
    }

    internal async Task RestoreAsync(string path)
    {
        if (IsRunning) return;
        if (!Connection.CanWrite)
        {
            Say("info", T.RestoreNeedsWriting);
            return;
        }
        // SQL is a file like the others, with its own questions.
        var format = Path.GetExtension(path).Equals(".sql", StringComparison.OrdinalIgnoreCase) ? BackupFormat.Sql : _formats[0];
        if (!Maker.Restores(format))
        {
            await Window.Model.RunFileAsync(Connection, HasSchema ? Schema : "", path);
            return;
        }
        if (Maker.Programs(true) is { Count: > 0 } names && _reader == null)
        {
            Say("bad", T.NoProgram(string.Join(" / ", names)), T.NoProgramText(Connection.ServerVersion));
            return;
        }
        if (await AskAsync(path) is not { } request) return;
        var (clock, started) = (Stopwatch.StartNew(), DateTimeOffset.Now);
        var outcome = "Failed";
        await RunAsync(async cancel =>
        {
            _progress.Text = T.RestoringNow;
            var settings = await Connection.SettingsAsync("", true, cancel);
            var warnings = await Ask(() => Maker.RestoreAsync(request, settings, _reader, cancel));
            outcome = "Complete";
            var done = T.RestoreDone(Path.GetFileName(path), clock.Elapsed);
            if (warnings.Length > 0) Say("warn", done, $"{T.CopyWarnings}: {warnings}");
            else Say("ok", done);
        }, T.RestoreFailed, () =>
        {
            outcome = "Unknown";
            Say("warn", T.RestoreStopped, T.RestoreStoppedText);
        });
        Window.Model.Ran(new(Connection.Profile.Id, Connection.Name, "", T.RestoreNote(path), started, clock.Elapsed, 0, outcome) { User = Connection.Profile.User }, Connection.Provider.Dialect.Syntax);
        await Window.Model.Explorer.RefreshAsync(Connection);
    }

    private async Task<RestoreRequest?> AskAsync(string path)
    {
        Dialog dialog = null!;
        var isFile = Connection.Provider.IsFile;
        var cleans = isFile;
        var database = isFile ? Path.GetFileName(Connection.Profile.Database) : Database;
        var name = new TextBox { Name = "RestoreName" }.With("mono");
        var confirm = Ui.Field(T.WriteToConfirm(database), name);
        var owners = Ui.Check(T.RestoreOwners, true);
        ToolTip.SetTip(owners, T.RestoreOwnersText);
        var content = Ui.Column(15);
        if (isFile) content.Children.Add(Ui.Note("warn", IconKind.TriangleAlert, T.RestoreReplaces, T.RestoreFileText));
        else
        {
            content.Children.Add(Ui.Column(8,
                Ui.Option(T.RestoreAdds, T.RestoreAddsText, true, () => Choose(false)),
                Ui.Option(T.RestoreReplaces, T.RestoreReplacesText, false, () => Choose(true))));
            content.Children.Add(owners);
        }
        if (Connection.Profile.Environment == DatabaseEnvironment.Production) content.Children.Add(Ui.Note("bad", IconKind.TriangleAlert, T.IsProductionTitle(Connection.Name), T.IsProductionText));
        content.Children.Add(confirm);
        dialog = new(T.RestoreTitle(Path.GetFileName(path)), content, T.RestoreAction, width: 540) { IsDanger = true, Icon = IconKind.RotateCcw, Subtitle = T.RestoreInto(database, isFile ? Connection.Name : Connection.Address) };
        name.TextChanged += (_, _) => Show();
        Show();
        return await Window.ShowAsync(dialog) ? new(path, Database, cleans, owners.IsChecked == true) : null;

        void Choose(bool replaces)
        {
            cleans = replaces;
            Show();
        }

        void Show() => dialog.CanAccept = name.Text == database;
    }
}
