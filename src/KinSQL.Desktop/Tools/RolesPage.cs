using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using KinSQL.Core.Admin;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Tables;

namespace KinSQL.Desktop.Tools;

/// <summary>Who can come into the server, and what each one can do with the tables of a schema.</summary>
internal sealed class RolesPage : ToolPage
{
    /// <summary>The changes of a role in a schema, that wait until they are applied.</summary>
    private sealed record Pending(ServerRole Role, string Schema, bool CanEnter, List<AccessChange> Changes);

    private readonly ListBox _roles;
    private readonly TextBox _search = Ui.Search(T.SearchRoles);
    private readonly TextBox _tables = Ui.Search(T.SearchTables, 200);
    private readonly ContentControl _head = new();
    private readonly ContentControl _warning = new();
    private readonly TextBlock _title = Ui.Line("", "section");
    private readonly DataList<TableAccess> _list;
    private readonly Border _card;
    private readonly StackPanel _sqlPart;
    private readonly SqlText? _sql;
    private readonly TextBlock _count = Ui.Line("", "bold warn");
    private readonly TextBlock _hint = Ui.Line("", "muted");
    private readonly Control _pencil = Ui.Icon(IconKind.Pencil, "warn");
    private readonly Button _discard, _apply, _new;
    private readonly Control _page;
    private readonly List<Pending> _pending = [];
    private RoleList _all = new([], true, true);
    private RoleAccess _access = new(true, []);
    // Whose permissions are the ones that are seen.
    private (string? Role, string Schema) _shown;
    private ServerRole? _role;
    private bool _isFilling;

    public RolesPage(PageTab tab, MainWindow window) : base(tab, window, T.Page(PageKind.Roles), saysWhen: false)
    {
        _new = Ui.Button(IsPostgres ? T.NewRole : T.NewAccount, () => _ = CreateAsync(), IconKind.Plus, name: "NewRoleButton");
        if (tab.Connection is { } connection)
        {
            Actions.Children.Add(new ModeButton(tab, window));
            _sql = new(connection.Provider.Dialect) { Name = "AccessSql" };
            connection.PropertyChanged += (_, _) => ShowAccess();
        }
        Actions.Children.Add(_new);

        _search.Name = "RoleSearch";
        _search.TextChanged += (_, _) => ShowRoles();
        _roles = new ListBox { Name = "Roles", ItemTemplate = Ui.Template<ServerRole>(RowOf) }.With("nav").Named(T.Page(PageKind.Roles));
        _roles.SelectionChanged += (_, _) =>
        {
            if (!_isFilling && _roles.SelectedItem is ServerRole role && role != _role) _ = ChooseAsync(role);
        };
        var side = new Border
        {
            Width = 216,
            Padding = new(10, 12),
            BorderThickness = new(0, 0, 1, 0),
            Child = new DockPanel { Children = { _search.Docked(Dock.Top), new Border { Padding = new(0, 10, 0, 0), Child = _roles } } },
        }.Paint(Border.BackgroundProperty, "SurfaceSubtle").Paint(Border.BorderBrushProperty, "Line");

        _tables.Name = "AccessSearch";
        _tables.TextChanged += (_, _) => ShowTables();
        _list = new(T.Permissions,
        [
            new(T.TableWord, "*", access => Ui.Row(10, Ui.Icon(IconKind.PanelsTopLeft, "ink2"), Tip(access.Table, "bold"))),
            .. RoleAccess.Privileges.Select(privilege => new ListColumn<TableAccess>(privilege, privilege == "SELECT" ? "104" : "92", access => CellOf(access, privilege)) { IsCentered = true }),
            new(T.OriginWord, "130", access => OriginOf(access)),
        ], "mid");
        _list.List.Name = "AccessList";
        _card = Ui.Card(new DockPanel
        {
            Children =
            {
                new Border { Padding = new(14, 12), Child = Ui.Spread(Ui.Column(0, _title, Ui.Line(T.PermissionsInText, "muted")), _tables) }.Docked(Dock.Top),
                _list,
            },
        });
        (_card.ClipToBounds, _card.VerticalAlignment) = (true, VerticalAlignment.Top);
        _sqlPart = Ui.Column(6, Ui.Line(T.SqlToRun, "bold"));
        if (_sql != null) _sqlPart.Children.Add(new Border { MaxHeight = 150, Child = Ui.Scroll(_sql) }.With("code"));
        var parts = Ui.Column(14, _head, _warning, _card, _sqlPart);
        var place = new Border { Padding = new(20, 16), Child = parts, ClipToBounds = true };
        // The table takes what is left, and it only makes controls for the rows that are seen.
        void Fit() => _card.MaxHeight = Math.Max(150, place.Bounds.Height - 32 - parts.Children.Where(part => part != _card && part.IsVisible).Sum(part => part.Bounds.Height + 14));
        foreach (var part in new Control[] { place, _head, _warning, _sqlPart }) part.SizeChanged += (_, _) => Fit();

        _discard = Ui.Button(T.DiscardEdits, Discard, classes: "ghost", name: "DiscardAccessButton");
        _apply = Ui.Button("", () => _ = ApplyAsync(), classes: "primary", name: "ApplyAccessButton");
        _count.Name = "PendingAccess";
        var foot = new ChangeFoot(tab, Ui.Row(8, _pencil, _count, _hint), _discard, _apply).With("tall");
        tab.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StructureTab.IsWorking)) ShowAccess(); };
        _page = new DockPanel { Children = { foot.Docked(Dock.Bottom), side.Docked(Dock.Left), place } };
    }

    protected override bool HasSchema => true;

    private bool IsPostgres => Tab.Connection?.Provider.Id == "postgresql";
    private bool CanChange => Connection.CanWrite && !Tab.IsWorking;
    private bool IsShown => _shown == (_role?.Id, Schema);
    private Pending? Current => _pending.FirstOrDefault(pending => pending.Role.Id == _role?.Id && pending.Schema == Schema);
    private int PendingCount => _pending.Sum(pending => pending.Changes.Count);

    private static TextBlock Tip(string text, string classes = "")
    {
        var line = Ui.Line(text, classes);
        ToolTip.SetTip(line, text);
        return line;
    }

    // The list of roles

    private static string KindOf(ServerRole role) => role.Kind switch { RoleKind.Super => T.RoleKindSuper, RoleKind.Login => T.RoleKindLogin, _ => T.RoleKindGroup };

    private static Control RowOf(ServerRole role)
    {
        var kind = string.Join(" · ", new[] { role.Host, KindOf(role), role.IsOfTheSystem ? T.RoleSystem : "" }.Where(part => part.Length > 0));
        var words = Ui.Column(0, Tip(role.Name, "bold"), Tip(kind, "small muted"));
        var row = new Grid { ColumnDefinitions = new("Auto,*"), Height = 43, ColumnSpacing = 9, Children = { Ui.Icon(role.Kind == RoleKind.Group ? IconKind.Users : IconKind.Key), words.At(1) } };
        words.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    protected override async Task ReadAsync(SqlSession session, CancellationToken cancel)
    {
        _all = await Ask(() => session.ListRolesAsync(cancel));
        Body = _page;
        ShowRoles();
        // The one that was seen, or the one of this connection.
        var role = _all.Roles.FirstOrDefault(known => known.Id == _role?.Id)
            ?? _all.Roles.FirstOrDefault(known => known.Name == Connection.Profile.User) ?? _all.Roles.FirstOrDefault();
        if (role != null) await ShowRoleAsync(session, role, cancel);
    }

    private void ShowRoles()
    {
        var written = (_search.Text ?? "").Trim();
        _isFilling = true;
        _roles.ItemsSource = _all.Roles.Where(role => written.Length > 0 ? role.Id.Contains(written, StringComparison.CurrentCultureIgnoreCase) : true).ToList();
        _roles.SelectedItem = _role;
        _isFilling = false;
    }

    private async Task ChooseAsync(ServerRole role)
    {
        _role = role;
        _list.IsEnabled = IsShown;
        try
        {
            var session = await Tab.SessionAsync(Connection);
            await ShowRoleAsync(session, role, Tab.Closed.Token);
        }
        catch (Exception) when (Tab.Closed.IsCancellationRequested)
        {
            // Nobody sees it any more.
        }
        catch (Exception error)
        {
            Say("bad", T.CouldNotRefresh, Errors.Describe(error));
        }
    }

    private async Task ShowRoleAsync(SqlSession session, ServerRole role, CancellationToken cancel)
    {
        var schema = Schema;
        _role = role;
        _isFilling = true;
        _roles.SelectedItem = role;
        _isFilling = false;
        // Until they are read, the ones of another one are not changed as if they were of this one.
        _list.IsEnabled = IsShown;
        var access = await Ask(() => session.ReadAccessAsync(role, schema, cancel));
        // Another one was chosen while it was read.
        if (_role != role || schema != Schema) return;
        _access = access;
        _shown = (role.Id, schema);
        _list.IsEnabled = true;
        if (Current is { } pending)
        {
            // What is already as it was wanted does not have to be done.
            pending.Changes.RemoveAll(change => access.Tables.FirstOrDefault(table => table.Table == change.Table) is not { } table || IsDirect(table, change.Privilege) == change.IsAllowed);
            _pending[_pending.IndexOf(pending)] = pending with { Role = role, CanEnter = access.CanEnter };
        }
        ShowHead(role);
        _title.Text = T.PermissionsIn(schema);
        ShowAccess();
    }

    private void ShowHead(ServerRole role)
    {
        var password = Ui.Button(T.ChangePassword, () => _ = ChangePasswordAsync(role), name: "PasswordButton");
        password.IsVisible = role.Kind != RoleKind.Group;
        var name = Tip(role.Id, "section");
        var facts = new Grid { ColumnDefinitions = new("*,*,*,*"), ColumnSpacing = 10 };
        var isGroup = role.Kind == RoleKind.Group;
        Add(T.MemberOfWord, role.MemberOf.Count > 0 ? string.Join(", ", role.MemberOf) : T.NoGroup, role.MemberOf.Count > 0 ? "accent" : "");
        Add(T.SessionsWord, isGroup ? "–" : T.SessionsOf(role.Sessions, role.ConnectionLimit));
        Add(T.ExpiresWord, isGroup ? "–" : role.IsExpired ? role.Expires is { } moment ? $"{T.ExpiredWord} · {moment}" : T.ExpiredWord : role.Expires ?? T.NeverWord, role.IsExpired ? "warn" : "");
        Add(T.CreateDatabasesWord, role.CanCreateDatabases ? T.Yes : T.No);
        _head.Content = Ui.Card(new Border { Padding = new(14, 13), Child = Ui.Column(10, Ui.Spread(name, password), facts) });

        void Add(string title, string value, string classes = "") => facts.Children.Add(Ui.Column(0, Ui.Line(title, "ink2"), Tip(value, $"bold {classes}".Trim())).At(facts.Children.Count));
    }

    // What it can do

    private static bool IsDirect(TableAccess access, string privilege) => access.Of(privilege).Any(source => source.Kind == AccessKind.Direct);

    private static string NameOf(AccessSource source) => source.Kind switch
    {
        AccessKind.Direct => T.DirectOrigin,
        AccessKind.Owner => T.OwnerOrigin,
        AccessKind.Super => T.RoleKindSuper,
        AccessKind.Role => source.Role,
        AccessKind.Everyone => T.EveryoneOrigin,
        AccessKind.Schema => T.SchemaOrigin,
        _ => T.ServerOrigin,
    };

    private static string NamesOf(IEnumerable<AccessSource> sources) => string.Join(", ", sources.Select(NameOf).Distinct());

    private static TextBlock OriginOf(TableAccess access)
    {
        var sources = access.Sources.SelectMany(pair => pair.Value).Distinct().ToList();
        // Who can do everything does not need the others.
        if (sources.Any(source => source.Kind == AccessKind.Super)) sources = [new(AccessKind.Super)];
        var names = sources.Select(NameOf).Distinct().ToList();
        var line = Ui.Line(names.Count switch { 0 => "–", 1 => names[0], _ => T.MixedOrigin }, "ink2");
        if (names.Count > 0) ToolTip.SetTip(line, names.Count == 1 ? names[0] : string.Join("\n", access.Sources.Select(pair => $"{pair.Key}: {NamesOf(pair.Value)}")));
        return line;
    }

    private Button CellOf(TableAccess access, string privilege)
    {
        var cell = new Button { MinWidth = 40, Height = 28, Padding = new(6, 0), HorizontalContentAlignment = HorizontalAlignment.Center, Tag = $"{access.Table}/{privilege}" }.With("ghost");
        var sources = access.Of(privilege);
        var others = sources.Where(source => source.Kind != AccessKind.Direct).ToList();
        var isDirect = IsDirect(access, privilege);
        // What another one gives, or what an owner has, is not removed here.
        var isFixed = others.Count > 0 && !isDirect;
        cell.Click += (_, _) =>
        {
            if (!CanChange || !IsShown || isFixed) return;
            Toggle(new(access.Table, privilege, !isDirect));
            Show();
        };
        Show();
        return cell;

        void Show()
        {
            var isChanged = Current?.Changes.Any(change => change.Table == access.Table && change.Privilege == privilege) == true;
            var isAllowed = isChanged ? !isDirect || others.Count > 0 : sources.Count > 0;
            cell.Content = isChanged ? isDirect ? Ui.Badge(T.RemovedMark, "bad", IconKind.Minus) : Ui.Badge(T.NewMark, "ok", IconKind.Plus)
                : isAllowed ? Ui.Icon(IconKind.Check, "ok") : Ui.Line("–", "muted");
            cell.Named(isAllowed ? T.AccessAllowed(privilege, access.Table) : T.AccessDenied(privilege, access.Table));
            // It is not disabled, so that it can still say why.
            cell.Focusable = CanChange && !isFixed;
            ToolTip.SetTip(cell, isFixed ? T.AccessFrom(NamesOf(others)) : isDirect && others.Count > 0 ? T.AccessAlso(NamesOf(others)) : null);
        }
    }

    private void Toggle(AccessChange change)
    {
        if (_role is not { } role) return;
        if (Current is not { } pending) _pending.Add(pending = new(role, Schema, _access.CanEnter, []));
        if (!pending.Changes.Remove(change)) pending.Changes.Add(change);
        Tab.Message = "";
        ShowPending();
    }

    private void Discard()
    {
        _pending.Clear();
        Tab.Message = "";
        ShowAccess();
    }

    private void ShowTables()
    {
        var written = (_tables.Text ?? "").Trim();
        _tables.IsVisible = written.Length > 0 || _access.Tables.Count > 12;
        // The cells are made again, because what can be done with them may have changed.
        _list.List.ItemsSource = null;
        _list.Show([.. _access.Tables.Where(table => table.Table.Contains(written, StringComparison.CurrentCultureIgnoreCase))]);
    }

    private void ShowAccess()
    {
        ShowTables();
        _new.IsEnabled = CanChange && _all.IsComplete;
        if (_head.Content is Border { Child: Border { Child: StackPanel { Children: [DockPanel top, ..] } } }) foreach (var button in top.Children.OfType<Button>()) button.IsEnabled = CanChange;
        _warning.Content = !_all.IsComplete ? Ui.Note("info", IconKind.Info, T.OnlyOwnRole)
            : !_access.CanEnter && _role != null ? Ui.Note("warn", IconKind.TriangleAlert, T.CannotEnter(_role.Name, Schema), T.CannotEnterText) : null;
        _warning.IsVisible = _warning.Content != null;
        ShowPending();
    }

    private List<string> Statements(SqlSession session) => [.. _pending.SelectMany(pending => session.AccessStatements(pending.Role, pending.Schema, pending.Changes, pending.CanEnter))];

    private async void ShowPending()
    {
        _pending.RemoveAll(pending => pending.Changes.Count == 0);
        var count = PendingCount;
        Tab.Keep(count > 0 ? T.DiscardStructureQuestion(Tab.Title) : null);
        _count.Text = T.UnsavedChanges(count);
        _hint.Text = Connection.CanWrite ? T.NoAccessChanges : T.NoAccessReadOnly;
        _count.IsVisible = _pencil.IsVisible = _discard.IsVisible = _sqlPart.IsVisible = count > 0;
        _hint.IsVisible = count == 0;
        _apply.Content = T.ApplyAccess(count);
        _apply.IsVisible = count > 0;
        _apply.IsEnabled = CanChange;
        if (count == 0 || _sql == null) return;
        try
        {
            var session = await Tab.SessionAsync(Connection);
            _sql.Sql = string.Join("\n", Statements(session).Select(statement => statement + ";"));
        }
        catch (Exception)
        {
            // Without a session nothing can be applied, and that is said when it is tried.
            _apply.IsEnabled = false;
        }
    }

    private async Task ApplyAsync()
    {
        if (!CanChange || PendingCount == 0) return;
        try
        {
            var statements = Statements(await Tab.SessionAsync(Connection));
            // What runs is on the page. In production, it is also asked.
            var isDone = Connection.Profile.Environment == DatabaseEnvironment.Production
                ? await Tab.ApplyAsync(new(T.ApplyAccess(PendingCount), "", T.ApplyAccess(PendingCount), Connection.Provider.Dialect), statements)
                : await Tab.RunSeenAsync(statements);
            if (!isDone && !Tab.HasProblem) return;
            var message = (Tab.Message, Tab.HasProblem);
            // The server is who says how they are now, also if only a part was saved.
            await RefreshAsync();
            if (isDone && _pending.Where(pending => pending.Role.Id == _role?.Id && pending.Schema == Schema).Sum(pending => pending.Changes.Count) is > 0 and var left) Say("warn", T.AccessNotChanged(left));
            if (isDone) _pending.Clear();
            ShowAccess();
            Tab.Show(message.Message, message.HasProblem);
        }
        catch (Exception error)
        {
            Say("bad", T.CouldNotRefresh, Errors.Describe(error));
        }
    }

    // The dialogs

    private static bool IsAscii(string password) => password.All(letter => letter is >= ' ' and <= '~');

    /// <summary>Two fields for a password, and what is wrong with them.</summary>
    private static (StackPanel Fields, TextBox First, Func<string?> Problem) PasswordFields(Action changed)
    {
        var (first, second) = (ConnectionForm.Secret("NewPasswordBox"), ConnectionForm.Secret("RepeatPasswordBox"));
        var problem = Ui.Text("", "small bad");
        first.Named(T.NewPassword);
        second.Named(T.RepeatPassword);
        first.TextChanged += (_, _) => Check();
        second.TextChanged += (_, _) => Check();
        Check();
        return (Ui.Column(12, Ui.Field(T.NewPassword, first), Ui.Field(T.RepeatPassword, second), problem), first, Problem);

        string? Problem() => string.IsNullOrEmpty(first.Text) ? "" : !IsAscii(first.Text) ? T.PasswordLetters : first.Text != (second.Text ?? "") ? string.IsNullOrEmpty(second.Text) ? "" : T.PasswordsDiffer : null;

        void Check()
        {
            problem.Text = Problem() ?? "";
            problem.IsVisible = problem.Text.Length > 0;
            changed();
        }
    }

    /// <summary>What has to be known before a password is sent.</summary>
    private IEnumerable<Control> Notes()
    {
        var profile = Connection.Profile;
        var isNear = profile.Options.Hops.Count > 0 || profile.Host is "localhost" or "127.0.0.1" or "::1" or "" || profile.Host.StartsWith('/');
        if (!_all.IsPrivate && !isNear) yield return Ui.Note("warn", IconKind.TriangleAlert, T.PasswordInClear, T.PasswordInClearText);
        if (profile.Environment == DatabaseEnvironment.Production) yield return Ui.Note("warn", IconKind.TriangleAlert, T.IsProductionTitle(Connection.Name), T.IsProductionText);
    }

    private async Task ChangePasswordAsync(ServerRole role)
    {
        if (!CanChange) return;
        var session = await Tab.SessionAsync(Connection);
        Dialog dialog = null!;
        Func<string?> problem = null!;
        var (fields, first, find) = PasswordFields(() => { if (dialog != null) dialog.CanAccept = problem() == null; });
        problem = find;
        var content = Ui.Column(15, fields, new Border { Child = new SqlText(Connection.Provider.Dialect, session.PasswordStatement(role, "x").Shown + ";") }.With("code"));
        content.Children.AddRange(Notes());
        dialog = new(T.ChangePasswordOf(role.Id), content, T.ChangePasswordAction, width: 480)
        {
            Icon = IconKind.Key,
            Subtitle = T.ChangePasswordText,
            NeedsClick = Connection.Profile.Environment == DatabaseEnvironment.Production,
            CanAccept = false,
        };
        if (await Window.ShowAsync(dialog) && problem() == null) await Tab.RunSeenAsync([session.PasswordStatement(role, first.Text!)]);
        first.Text = "";
    }

    private async Task CreateAsync()
    {
        if (!CanChange) return;
        var session = await Tab.SessionAsync(Connection);
        Dialog dialog = null!;
        Action changed = () => { };
        var isLogin = true;
        var name = new TextBox { Name = "RoleNameBox" }.With("mono").Named(T.NameLabel);
        var host = new TextBox { Name = "RoleHostBox", Text = "%" }.With("mono").Named(T.FromHost);
        var groups = _all.Roles.Where(role => role.Kind == RoleKind.Group && !role.IsOfTheSystem).ToList();
        var group = Ui.Choice([T.NoGroup, .. groups.Select(role => role.Id)], 0, _ => changed()).Named(T.MemberOfWord);
        group.Name = "RoleGroupBox";
        var databases = Ui.Check(T.CreateDatabasesWord, false, _ => changed());
        var sql = new SqlText(Connection.Provider.Dialect) { Name = "FormSql" };
        var code = new Border { Child = sql }.With("code");
        var exists = Ui.Text("", "small bad");
        var (fields, first, problem) = PasswordFields(() => changed());
        var hostField = Ui.Field(T.FromHost, host, T.FromHostHelp);
        var type = Ui.Segmented(T.RoleType, [T.RoleKindLogin, T.RoleKindGroup], 0, at =>
        {
            isLogin = at == 0;
            changed();
        });
        type.HorizontalAlignment = HorizontalAlignment.Left;
        var groupField = Ui.Field(T.MemberOfWord, group);
        groupField.IsVisible = groups.Count > 0;
        var typeField = Ui.Field(T.RoleType, type);
        typeField.IsVisible = session.HasGroups;
        var content = Ui.Column(12, typeField, Ui.Field(T.NameLabel, name), exists, hostField, fields, groupField, databases, code);
        content.Children.AddRange(Notes());
        name.TextChanged += (_, _) => changed();
        host.TextChanged += (_, _) => changed();
        dialog = new(IsPostgres ? T.NewRole : T.NewAccount, content, IsPostgres ? T.CreateRoleAction : T.CreateAccountAction, width: 500) { Icon = IconKind.Users, NeedsClick = Connection.Profile.Environment == DatabaseEnvironment.Production };
        changed = Show;
        Show();
        if (await Window.ShowAsync(dialog) && Make(first.Text ?? "") is { } statements && await Tab.RunSeenAsync(statements))
        {
            var wanted = name.Text!.Trim();
            _role = _all.Roles.FirstOrDefault(role => role.Name == wanted) ?? new(wanted, IsPostgres || !isLogin ? "" : (host.Text ?? "").Trim(), RoleKind.Login);
            await RefreshAsync();
        }
        first.Text = "";

        IReadOnlyList<SecretStatement>? Make(string password)
        {
            var wanted = (name.Text ?? "").Trim();
            var from = (host.Text ?? "").Trim();
            if (wanted.Length == 0 || (isLogin && (password.Length == 0 || (!IsPostgres && from.Length == 0)))) return null;
            return session.CreateStatements(new(wanted, isLogin && !IsPostgres ? from : "", isLogin, password, group.SelectedIndex > 0 ? groups[group.SelectedIndex - 1].Id : "", databases.IsChecked == true), _all.Roles);
        }

        void Show()
        {
            var wanted = (name.Text ?? "").Trim();
            var id = isLogin && !IsPostgres ? $"{wanted}@{(host.Text ?? "").Trim()}" : wanted;
            var isKnown = _all.Roles.Any(role => role.Id == id);
            exists.Text = T.RoleExists(id);
            exists.IsVisible = isKnown;
            hostField.IsVisible = isLogin && !IsPostgres;
            fields.IsVisible = isLogin;
            // The password does not have to be ready to see what will run.
            var shown = Make("x");
            code.IsVisible = shown != null;
            sql.Sql = shown == null ? "" : string.Join("\n", shown.Select(statement => statement.Shown + ";"));
            dialog.CanAccept = shown != null && !isKnown && (!isLogin || problem() == null);
        }
    }
}
