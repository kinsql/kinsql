using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Shell;

/// <summary>How the application looks and what it does. Each change is used and saved at once.</summary>
internal sealed class PreferencesPage : UserControl, IPage
{
    private static readonly Texts T = Texts.Current;
    private static readonly string[] Parts = ["appearance", "editor", "shortcuts", "privacy", "updates", "about"];

    private readonly PageTab _tab;
    private readonly MainWindow _window;
    private readonly Settings _settings;
    private readonly ListBox _nav;
    private readonly ContentControl _body = new();

    public PreferencesPage(PageTab tab, MainWindow window)
    {
        (_tab, _window, _settings) = (tab, window, window.Model.Settings);
        var entries = new (IconKind Icon, string Name)[]
        {
            (IconKind.Palette, T.Appearance), (IconKind.CodeXml, T.EditorAndQueries), (IconKind.Keyboard, T.ShortcutsTitle),
            (IconKind.ShieldCheck, T.Privacy), (IconKind.RefreshCw, T.UpdatesTitle), (IconKind.Info, T.About),
        };
        _nav = new ListBox { Name = "PreferencesNav", ItemsSource = entries.Select(entry => new Tuple<IconKind, string>(entry.Icon, entry.Name)).ToList(), ItemTemplate = Ui.Template<Tuple<IconKind, string>>(entry => Ui.Row(10, Ui.Icon(entry.Item1), Ui.Line(entry.Item2))) }.With("nav").Named(T.Preferences);
        _nav.SelectionChanged += (_, _) => ShowPart();
        Content = new Grid
        {
            ColumnDefinitions = new("196,*"),
            Children =
            {
                new Border { Child = _nav, Padding = new(12, 14), BorderThickness = new(0, 0, 1, 0) }.Paint(Border.BorderBrushProperty, "Line").Paint(Border.BackgroundProperty, "SurfaceSubtle"),
                _body.At(1),
            },
        };
        _nav.SelectedIndex = Math.Max(0, Array.IndexOf(Parts, tab.Part));
    }

    public void Shown()
    {
        if (_tab.Part.Length > 0) _nav.SelectedIndex = Math.Max(0, Array.IndexOf(Parts, _tab.Part));
        _tab.Part = "";
    }

    private void ShowPart()
    {
        var content = _nav.SelectedIndex switch { 0 => Appearance(), 1 => EditorPart(), 2 => ShortcutsPart(), 3 => Privacy(), 4 => UpdatesPart(), _ => About() };
        content.MaxWidth = 740;
        content.HorizontalAlignment = HorizontalAlignment.Left;
        // Without this, a short page is as narrow as its texts.
        _body.Content = new ScrollViewer { Content = new Border { Padding = new(28, 20), Child = new Grid { ColumnDefinitions = [new(1, GridUnitType.Star) { MaxWidth = 740 }], Children = { content } } } };
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    private static StackPanel Part(string title, params ReadOnlySpan<Control> children)
    {
        var part = Ui.Column(0, Ui.Text(title, "section"));
        foreach (var child in children) part.Children.Add(child);
        part.Margin = new(0, 0, 0, 24);
        return part;
    }

    // Appearance

    private StackPanel Appearance()
    {
        var themes = new Grid { ColumnDefinitions = new("*,12,*,12,*"), Margin = new(0, 10, 0, 0) };
        var i = 0;
        foreach (var (theme, name, colors) in new (ColorTheme, string, string[])[]
        {
            (ColorTheme.Light, T.ThemeLight, ["#FFFFFF", "#F3F4FA", "#D8DAE6", "#5157D6", "#40485D"]),
            (ColorTheme.Dark, T.ThemeDark, ["#1C2038", "#15182C", "#383E5E", "#B0B9FF", "#F3F4FA"]),
            (ColorTheme.System, T.ThemeSystem, ["#FFFFFF", "#15182C", "#D8DAE6", "#5157D6", "#40485D"]),
        })
        {
            var card = new RadioButton { GroupName = "Theme", IsChecked = _settings.Theme == theme, HorizontalAlignment = HorizontalAlignment.Stretch, Content = Ui.Column(10, Miniature(colors), Ui.Text(name, "bold")) }.With("option").Named(name);
            card.IsCheckedChanged += (_, _) => { if (card.IsChecked == true) _settings.Theme = theme; };
            themes.Children.Add(card.At(i));
            i += 2;
        }
        string[] languages = ["", "es", "en"];
        int[] scales = [90, 100, 110, 125];
        var nullText = new TextBox { Text = _settings.NullText, Width = 180, MaxLength = 20 }.With("mono");
        nullText.TextChanged += (_, _) => _settings.NullText = nullText.Text is { Length: > 0 } text ? text : "NULL";
        return Ui.Column(0,
            Part(T.ThemeTitle, themes),
            Part(T.Interface,
                Ui.Setting(T.Language, T.LanguageText, Wide(Ui.Choice([T.LanguageSystem, "Español", "English"], Math.Max(0, Array.IndexOf(languages, _settings.Language)), at => _settings.Language = languages[at]))),
                Ui.Setting(T.InterfaceSize, T.InterfaceSizeText, Ui.Segmented(T.InterfaceSize, [.. scales.Select(scale => $"{scale} %")], Math.Max(0, Array.IndexOf(scales, _settings.Scale)), at => _settings.Scale = scales[at])),
                Ui.Setting(T.TableDensity, "", Ui.Segmented(T.TableDensity, [T.DensityCompact, T.DensityNormal, T.DensityWide], (int)_settings.Density, at => _settings.Density = (Density)at)),
                Ui.Setting(T.ReduceMotion, "", Ui.Switch(_settings.ReduceMotion, isOn => _settings.ReduceMotion = isOn))),
            Part(T.DataTitle,
                Ui.Setting(T.NumberFormatTitle, T.NumberFormatText, Wide(Ui.Choice([T.AsServer, "1.234,56", "1,234.56", "1 234,56"], (int)_settings.Numbers, at => _settings.Numbers = (NumberFormat)at))),
                Ui.Setting(T.ShowNullAs, "", nullText)));
    }

    private static ComboBox Wide(ComboBox box, double width = 180)
    {
        box.Width = width;
        return box;
    }

    /// <summary>The window, drawn with a few shapes.</summary>
    private static Border Miniature(string[] colors)
    {
        var (surface, side, line, accent, ink) = (Brush.Parse(colors[0]), Brush.Parse(colors[1]), Brush.Parse(colors[2]), Brush.Parse(colors[3]), Brush.Parse(colors[4]));
        var canvas = new Canvas { Height = 84, ClipToBounds = true, Background = surface };
        Add(0, 0, 46, 84, side);
        Add(46, 0, 1, 84, line);
        Add(47, 14, 400, 1, line);
        Add(8, 24, 28, 4, line);
        Add(8, 34, 24, 4, accent);
        Add(8, 44, 28, 4, line);
        Add(58, 24, 26, 4, accent);
        Add(88, 24, 44, 4, ink);
        Add(58, 34, 62, 4, ink);
        Add(47, 50, 400, 1, line);
        Add(58, 58, 90, 4, line);
        Add(58, 68, 74, 4, line);
        return new Border { Child = canvas, CornerRadius = new(5), ClipToBounds = true, BorderThickness = new(1), BorderBrush = line };

        void Add(double x, double y, double width, double height, IBrush brush)
        {
            var shape = new Border { Width = width, Height = height, Background = brush, CornerRadius = new(height > 1 && width < 100 ? 2 : 0) };
            Canvas.SetLeft(shape, x);
            Canvas.SetTop(shape, y);
            canvas.Children.Add(shape);
        }
    }

    // Editor

    private StackPanel EditorPart()
    {
        string[] fonts = ["", .. FontManager.Current.SystemFonts.Select(font => font.Name).Where(name => name.Contains("Mono", StringComparison.OrdinalIgnoreCase) || name.Contains("Code", StringComparison.OrdinalIgnoreCase) || name is "Consolas" or "Menlo" or "Courier New").Distinct().Order()];
        int[] sizes = [11, 12, 13, 14, 15, 16, 18, 20];
        int[] indents = [2, 4, 8];
        int[] limits = [0, 30, 60, 300, 900, 3600];
        var preview = new TextBlock().With("mono");
        ShowPreview();
        return Ui.Column(0,
            Part(T.EditorTitle,
                Ui.Setting(T.FontTitle, "", Wide(Ui.Choice(["DM Mono", .. fonts.Skip(1)], Math.Max(0, Array.IndexOf(fonts, _settings.EditorFont)), at => _settings.EditorFont = fonts[at]))),
                Ui.Setting(T.SizeAndIndent, "", Ui.Row(8,
                    Wide(Ui.Choice([.. sizes.Select(size => $"{size} px")], Math.Max(0, Array.IndexOf(sizes, _settings.EditorSize)), at => _settings.EditorSize = sizes[at]), 86).Named(T.TextSize),
                    Wide(Ui.Choice([.. indents.Select(T.Spaces)], Math.Max(0, Array.IndexOf(indents, _settings.Indent)), at => { _settings.Indent = indents[at]; ShowPreview(); }), 112).Named(T.Indentation))),
                Ui.Setting(T.KeywordsWhenFormatting, "", Ui.Segmented(T.KeywordsWhenFormatting, [T.UpperCase, T.LowerCase, T.AsWritten], (int)_settings.Keywords, at => { _settings.Keywords = (KeywordCase)at; ShowPreview(); })),
                Ui.Setting(T.SuggestWhileWriting, T.SuggestWhileWritingText, Ui.Switch(_settings.Suggests, isOn => _settings.Suggests = isOn)),
                With(new Border { Child = preview }.With("code"), border => border.Margin = new(0, 12, 0, 0))),
            Part(T.RunningTitle,
                Ui.Setting(T.UseParameters, T.UseParametersText, Ui.Switch(_settings.UsesParameters, isOn => _settings.UsesParameters = isOn)),
                Ui.Setting(T.TimeLimit, T.TimeLimitText, Wide(Ui.Choice([.. limits.Select(seconds => seconds == 0 ? T.NoLimit : T.Duration(TimeSpan.FromSeconds(seconds)))], Math.Max(0, Array.IndexOf(limits, _settings.Timeout)), at => _settings.Timeout = limits[at]), 140)),
                Ui.Setting(T.WarnOfWhole, T.WarnOfWholeText, Ui.Switch(_settings.WarnsOfWholeTables, isOn => _settings.WarnsOfWholeTables = isOn)),
                Ui.Setting(T.SaveEach, T.SaveEachText, Ui.Switch(_settings.SavesEachStatement, isOn => _settings.SavesEachStatement = isOn))));

        void ShowPreview() => preview.Text = SqlFormatter.Format("Select status, count(*) From shop.orders Where total > 20 Group By status", Providers.All[0].Dialect, _settings.Indent,
            _settings.Keywords switch { KeywordCase.Upper => WordCase.Upper, KeywordCase.Lower => WordCase.Lower, _ => WordCase.AsWritten });
    }

    private static T2 With<T2>(T2 control, Action<T2> change)
    {
        change(control);
        return control;
    }

    // Shortcuts

    private string _listening = "";
    private string _wrong = "";

    private StackPanel ShortcutsPart()
    {
        var search = Ui.Search(T.SearchAction, 220);
        var groups = Ui.Column(16);
        search.TextChanged += (_, _) => ShowGroups();
        var top = Ui.Spread(Ui.Text(T.ShortcutsTitle, "section"), search, Ui.Button(T.Reset, () =>
        {
            _settings.Shortcuts = [];
            _listening = "";
            ShowGroups();
        }, name: "ResetShortcutsButton"));
        top.Margin = new(0, 0, 0, 14);
        ShowGroups();
        return Ui.Column(0, top, groups);

        void ShowGroups()
        {
            groups.Children.Clear();
            var written = (search.Text ?? "").Trim();
            foreach (var group in Enum.GetValues<ActionGroup>())
            {
                var rows = Ui.Column(0);
                foreach (var action in _window.Actions.Where(action => action.Group == group && (action.Name.Contains(written, StringComparison.CurrentCultureIgnoreCase) || Shortcuts.Show(action.Gesture).Contains(written, StringComparison.CurrentCultureIgnoreCase)))) rows.Children.Add(Row(action));
                if (rows.Children.Count == 0) continue;
                rows.Children.Insert(0, new Border { Padding = new(14, 8), Child = Ui.Text(T.Name(group), "small bold ink2") }.Paint(Border.BackgroundProperty, "SurfaceApp"));
                groups.Children.Add(Ui.Card(rows));
            }
        }

        Border Row(AppAction action)
        {
            var isListening = _listening == action.Id;
            var keys = Ui.Row(4);
            keys.VerticalAlignment = VerticalAlignment.Center;
            if (isListening) keys.Children.Add(Ui.Line(_wrong.Length > 0 ? _wrong : T.PressKeys, _wrong.Length > 0 ? "bold bad" : "bold accent"));
            else foreach (var part in Shortcuts.Parts(action.Gesture)) keys.Children.Add(Ui.Key(part));
            // The ones without an action are of the grid, and their keys do not change.
            var change = isListening ? Ui.Button("Esc", () => Listen("")) : Ui.Button(T.ChangeShortcut(action.Name), () => Listen(action.Id), IconKind.Pencil, "ghost small");
            change.IsVisible = action.Run != null;
            change.HorizontalAlignment = HorizontalAlignment.Right;
            var row = new Border { MinHeight = 34, Padding = new(14, 4), BorderThickness = new(0, 1, 0, 0), Focusable = isListening, Child = new Grid { ColumnDefinitions = new("*,250,54"), Children = { Ui.Line(action.Name), keys.At(1), change.At(2) } } }
                .Paint(Border.BorderBrushProperty, "LineSoft");
            if (!isListening) return row;
            row.Paint(Border.BackgroundProperty, "AccentSoft");
            row.AttachedToVisualTree += (_, _) => row.Focus();
            row.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None) Listen("");
                else if (Shortcuts.Read(e) is { } pressed) Choose(action, pressed);
                e.Handled = true;
            }, RoutingStrategies.Tunnel);
            return row;
        }

        void Listen(string id)
        {
            (_listening, _wrong) = (id, "");
            _window.IsListening = id.Length > 0;
            ShowGroups();
        }

        void Choose(AppAction action, string pressed)
        {
            var gesture = Shortcuts.Parse(pressed);
            if (gesture == null || !Shortcuts.IsUsable((KeyGesture)gesture)) _wrong = T.NeedsControl;
            else if (_window.Actions.FirstOrDefault(other => other.Id != action.Id && Equals(other.Gesture, gesture)) is { } used) _wrong = T.UsedBy(used.Name);
            else
            {
                var changed = new Dictionary<string, string>(_settings.Shortcuts) { [action.Id] = pressed };
                if (pressed == action.Keys) changed.Remove(action.Id);
                _settings.Shortcuts = changed;
                Listen("");
                return;
            }
            ShowGroups();
        }
    }

    // Privacy

    private StackPanel Privacy()
    {
        int[] days = [0, 7, 30, 90, 365];
        var model = _window.Model;
        var note = Ui.Text(T.PrivacyText, "ink2");
        note.Margin = new(0, 4, 0, 8);
        var folder = _window.Folder;
        var path = Ui.Line($"{folder} · {T.Bytes(SizeOf(folder))}", "small mono ink2");
        path.TextWrapping = TextWrapping.Wrap;
        var actions = Ui.Row(8, Ui.Button(T.OpenFolder, () => _ = OpenAsync(), IconKind.FolderOpen), Ui.Button(T.DeleteEverything, () => _ = DeleteAsync(), classes: "quiet", name: "DeleteEverythingButton"));
        var local = Ui.Setting(T.LocalData, "", actions);
        ((StackPanel)((Grid)local.Child!).Children[0]).Children.Add(path);
        return Ui.Column(0,
            Part(T.Privacy, note, Ui.Setting(T.FindUpdate, T.LookForUpdatesText, Ui.Switch(_settings.ChecksUpdates, isOn => _settings.ChecksUpdates = isOn))),
            Part(T.InThisComputer,
                Ui.Setting(T.Passwords, T.PasswordsText, model.CanKeepSecrets ? Ui.Badge(T.StoreAvailable, "ok", IconKind.Check) : Ui.Badge(T.StoreMissing, "warn", IconKind.TriangleAlert)),
                Ui.Setting(T.HistoryTitle, T.HistoryText, Wide(Ui.Choice([.. days.Select(count => count == 0 ? T.DoNotKeep : T.Days(count))], Math.Max(0, Array.IndexOf(days, _settings.HistoryDays)), at => model.KeepHistory(days[at])), 120)),
                Ui.Setting(T.KeepTabs, T.KeepTabsText, Ui.Switch(_settings.KeepsTabs, isOn => model.KeepTabs(isOn))),
                local));

        async Task OpenAsync()
        {
            if (TopLevel.GetTopLevel(this) is { } top) await Avalonia.Platform.Storage.LauncherExtensions.LaunchDirectoryInfoAsync(top.Launcher, new(folder));
        }

        async Task DeleteAsync()
        {
            if (!await _window.ShowAsync(new Dialog(T.DeleteEverythingTitle, Dialog.Text(T.DeleteEverythingText), T.DeleteEverythingAction) { IsDanger = true, Icon = IconKind.Trash2 })) return;
            await model.ForgetEverythingAsync();
            ShowPart();
        }
    }

    private static long SizeOf(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    // Updates

    private StackPanel UpdatesPart()
    {
        var updates = _window.Updates;
        var card = new Border { Padding = new(18) }.With("card");
        card.AttachedToVisualTree += (_, _) => { updates.PropertyChanged += OnChanged; ShowState(); };
        card.DetachedFromVisualTree += (_, _) => updates.PropertyChanged -= OnChanged;
        card.Margin = new(0, 10, 0, 0);
        var last = _settings.LastCheck == default ? T.NeverChecked : T.Moment(_settings.LastCheck);
        return Ui.Column(0,
            Part(T.UpdatesTitle, card),
            Part(T.Channel,
                With(Ui.Column(8,
                    Channel("Stable", T.ChannelStable, false),
                    Channel("Preview", T.ChannelPreview, true)), panel => panel.Margin = new(0, 10, 0, 0)),
                Ui.Setting(T.LookForUpdates, T.LookForUpdatesText, Ui.Switch(_settings.ChecksUpdates, isOn => _settings.ChecksUpdates = isOn)),
                Ui.Setting(T.DownloadInBackground, T.DownloadInBackgroundText, Ui.Switch(_settings.DownloadsUpdates, isOn => _settings.DownloadsUpdates = isOn)),
                Ui.Setting(T.LastCheck, last, Ui.Button(T.LookNow, () => _ = updates.FindAsync(), IconKind.RefreshCw, name: "UpdateButton"))));

        void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowState();

        RadioButton Channel(string name, string text, bool isPreview)
        {
            var option = Ui.Option(name, text, _settings.UsesPreviews == isPreview, () => _settings.UsesPreviews = isPreview);
            option.GroupName = "Channel";
            return option;
        }

        void ShowState()
        {
            var (title, text) = !updates.IsInstalled ? ($"KinSQL {Updates.Version}", T.NotInstalled(Updates.Repository)) : updates.State switch
            {
                UpdateState.Looking => ($"KinSQL {Updates.Version}", T.FindingUpdate),
                UpdateState.IsLast => ($"KinSQL {Updates.Version}", T.IsLastVersion),
                UpdateState.Found => ($"KinSQL {updates.Found}", T.UpdateFound(updates.Found)),
                UpdateState.Downloading => ($"KinSQL {updates.Found}", T.DownloadingUpdate(updates.Percent)),
                UpdateState.Ready => ($"KinSQL {updates.Found}", T.UpdateReady),
                UpdateState.Failed => ($"KinSQL {Updates.Version}", T.UpdateFailed(updates.Problem)),
                _ => ($"KinSQL {Updates.Version}", T.UpdateNote),
            };
            var words = Ui.Column(2, Ui.Text(title, "section"), Ui.Text(text, "ink2"));
            var icon = new AppIcon { Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 0, 14, 0) };
            var right = Ui.Row(8);
            if (updates.State == UpdateState.Found) right.Children.Add(Ui.Button(T.DownloadUpdate, () => _ = updates.DownloadAsync(), IconKind.Download, "primary"));
            if (updates.State == UpdateState.Ready) right.Children.Add(Ui.Button(T.RestartNow, () => _window.Restart(updates.ApplyAfterClosing), classes: "primary"));
            card.Child = new DockPanel { Children = { icon.Docked(Dock.Left), right.Docked(Dock.Right), words } };
        }
    }

    // About

    private StackPanel About()
    {
        var system = $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} · {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}";
        // Nothing of the connections is here, so it can be sent to anybody.
        var diagnosis = $"KinSQL {Updates.Build}\n{system}\n.NET {Environment.Version}\n{T.InstalledWord}: {(_window.Updates.IsInstalled ? "yes" : "no")}";
        var licenses = Ui.Button(T.Licenses, () => _ = _window.ShowAsync(new Dialog(T.Licenses, new AvaloniaEdit.TextEditor { IsReadOnly = true, Height = 420, FontSize = 12, Text = ReadLicenses() }.Named(T.Licenses), T.Close, width: 720) { IsNotice = true }), IconKind.FileText, name: "LicensesButton");
        var motto = new TextBlock { Text = "Better tools belong to everyone.", FontSize = 21, LineHeight = 28, FontWeight = FontWeight.Bold, Margin = new(0, 18, 0, 6) };
        motto[!TextBlock.FontFamilyProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("BrandFont");
        var actions = Ui.Row(8, Ui.Button(T.SeeInGitHub, () => Launch(Updates.Repository), IconKind.ExternalLink, "primary"), Ui.Button(T.ReportProblem, () => Launch($"{Updates.Repository}/issues/new/choose"), IconKind.CircleAlert), licenses);
        actions.Margin = new(0, 18, 0, 24);
        return Ui.Column(0, new Lockup(148), motto, Ui.Text(T.AboutText, "ink2"), actions,
            Ui.Setting(T.VersionWord, "", Ui.Line(Updates.Version, "mono")),
            Ui.Setting(T.SystemWord, "", Ui.Line(system, "mono")),
            Ui.Setting(T.Diagnosis, T.DiagnosisText, Ui.Button(T.Copy, () => Copy(diagnosis), IconKind.Copy)));

        void Launch(string address)
        {
            if (TopLevel.GetTopLevel(this) is { } top) _ = top.Launcher.LaunchUriAsync(new(address));
        }

        async void Copy(string text)
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            try { await clipboard.SetTextAsync(text); }
            catch (Exception) { /* Another program has the clipboard open. */ }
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
