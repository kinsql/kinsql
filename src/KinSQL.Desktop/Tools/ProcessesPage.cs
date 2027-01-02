using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using KinSQL.Core.Admin;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Tools;

/// <summary>The sessions of the server: what they run, who makes them wait and how to stop them.</summary>
internal sealed class ProcessesPage : ToolPage
{
    private readonly TextBlock _count = Ui.Line("", "section");
    private readonly TextBlock _active = Ui.Line("", "ink2");
    private readonly TextBox _search = Ui.Search(T.SearchSessions, 232);
    private readonly ComboBox _state;
    private readonly DataList<ServerProcess> _list;
    private readonly ContentControl _detail = new();
    private readonly Control _page;
    private IReadOnlyList<ServerProcess> _all = [];
    private bool _canStop;

    public ProcessesPage(PageTab tab, MainWindow window) : base(tab, window, T.ProcessesTitle)
    {
        _state = Ui.Choice([T.AllStates, T.ActiveState, T.IdleInTransactionState, T.IdleState], 0, _ => ShowList()).Named(T.State);
        _state.Width = 158;
        _search.Name = "ProcessSearch";
        _search.TextChanged += (_, _) => ShowList();
        _list = new(T.ProcessesTitle,
        [
            new(T.Pid, "76", process => Ui.Line(Text(process.Id))),
            new(T.User, "108", process => Tip(process.User)),
            new(T.Application, "134", process => Tip(process.IsOwn ? $"{(process.Application.Length > 0 ? process.Application : "KinSQL")} · {T.OwnSession}" : process.Application.Length > 0 ? process.Application : "–")),
            new(T.State, "160", StateOf),
            new(T.WaitEvent, "134", process => Tip(process.Wait.Length > 0 ? process.Wait : "–", process.WaitType == "Lock" ? "mono warn" : "mono")),
            new(T.CurrentQuery, "*", process => Ui.Line(process.State == ProcessState.Active && process.Sql.Length > 0 ? OneLine(process.Sql) : "–", "mono")),
            new(T.InThisState, "112", process => Ui.Line(process.InState is { } time ? T.Clock(time) : "–", "mono"), true),
        ], "lined grid")
        { Chosen = ShowDetail, Name = "Processes" };
        var split = new GridSplitter { ResizeDirection = GridResizeDirection.Rows }.With("split");
        _page = new LowPage(new Grid
        {
            RowDefinitions = new("Auto,*,Auto,262"),
            Children =
            {
                new Border { Child = Ui.Spread(Ui.Row(6, _count, _active), _search, _state) }.With("bar"),
                _list.At(0, 1), split.At(0, 2), _detail.At(0, 3),
            },
        }, 450);
        if (tab.Connection is { } connection) tab.Follow(connection, () => { if (connection.CanWrite != _canStop) ShowDetail(_list.Selected); });
    }

    private static string Text(long id) => id.ToString(CultureInfo.InvariantCulture);
    private static string Ids(IEnumerable<long> ids) => string.Join(", ", ids.Select(Text));

    // The list draws one line, and a query can have thousands.
    private static string OneLine(string sql) => string.Join(' ', (sql.Length > 300 ? sql[..300] : sql).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static TextBlock Tip(string text, string classes = "")
    {
        var line = Ui.Line(text, classes);
        ToolTip.SetTip(line, text);
        return line;
    }

    private static string NameOf(ServerProcess process) => process.State switch
    {
        ProcessState.Active => T.ActiveState,
        ProcessState.Idle => T.IdleState,
        ProcessState.IdleInTransaction => T.IdleInTransactionState,
        _ => process.StateText.Length > 0 ? process.StateText : "–",
    };

    private static Border StateOf(ServerProcess process)
    {
        var badge = Ui.Badge(NameOf(process), process.State switch { ProcessState.Active => "ok", ProcessState.IdleInTransaction => "warn", _ => "" });
        badge.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        return badge;
    }

    protected override async Task ReadAsync(SqlSession session, CancellationToken cancel)
    {
        _all = await Ask(() => session.ListProcessesAsync(cancel));
        Body = _page;
        _count.Text = T.SessionCount(_all.Count);
        _active.Text = $"·  {T.ActiveCount(_all.Count(process => process.State == ProcessState.Active))}";
        ToolTip.SetTip(_count, T.OnlyOwnSessions);
        ShowList();
    }

    private void ShowList()
    {
        var written = (_search.Text ?? "").Trim();
        ProcessState? state = _state.SelectedIndex switch { 1 => ProcessState.Active, 2 => ProcessState.IdleInTransaction, 3 => ProcessState.Idle, _ => null };
        var found = _all.Where(process => (state == null || process.State == state)
            && (written.Length == 0 || Text(process.Id).StartsWith(written, StringComparison.Ordinal) || new[] { process.User, process.Application }.Any(text => text.Contains(written, StringComparison.CurrentCultureIgnoreCase)))).ToList();
        _list.Show(found, process => process.Id);
        // The one that waits is what is looked for.
        if (_list.Selected == null && found.Count > 0) _list.Selected = found.FirstOrDefault(process => process.IsBlocked) ?? found.FirstOrDefault(process => process.State == ProcessState.Active && !process.IsOwn) ?? found[0];
        ShowDetail(_list.Selected);
    }

    private void ShowDetail(ServerProcess? process)
    {
        if (process == null)
        {
            _detail.Content = Ui.Empty(T.NoSessionSelected);
            return;
        }
        var isActive = process.State == ProcessState.Active;
        var bar = Ui.Spread(Ui.Row(9, Ui.Line(T.SessionTitle(process.Id), "section"), StateOf(process)));
        var actions = (StackPanel)bar.Children[0];
        _canStop = Connection.CanWrite;
        if (!process.IsOwn && _canStop)
        {
            if (isActive) actions.Children.Add(Ui.Line(T.KeepsConnection, "muted"));
            actions.Children.Add(isActive
                ? Ui.Button(T.CancelQueryMore, () => _ = StopAsync(process), IconKind.CircleStop, name: "StopProcessButton")
                : Ui.Button(T.EndSessionMore, () => _ = StopAsync(process), IconKind.CircleStop, name: "StopProcessButton"));
        }
        var left = Ui.Column(10);
        if (!process.IsOwn && !_canStop)
        {
            var note = Ui.Note("", IconKind.Lock, T.StopNeedsWriting, T.StopNeedsWritingText);
            note.Name = "StopNote";
            left.Children.Add(note);
            actions.Children.Add(Ui.Button(T.AllowWriting, () => _ = Window.Model.AllowWritingAsync(Connection, true), name: "AllowStopButton"));
        }
        if (process.IsBlocked) left.Children.Add(Ui.Note("warn", IconKind.Lock, T.WaitsFor(Ids(process.BlockedBy))));
        if (_all.Where(other => other.BlockedBy.Contains(process.Id)).Select(other => other.Id).ToList() is { Count: > 0 } waiting) left.Children.Add(Ui.Note("warn", IconKind.Lock, T.Blocks(Ids(waiting))));
        var details = new List<(string, string)>();
        if (process.Wait.Length > 0) details.Add((T.WaitType, process.WaitType.Length > 0 ? $"{process.WaitType} / {process.Wait}" : process.Wait));
        if (process.QueryStart is { } started) details.Add((T.QueryStarted, started.ToLocalTime().Date == DateTime.Today ? started.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) : T.Stamp(started)));
        if (process.Database.Length > 0) details.Add((T.Database, process.Database));
        if (process.Client.Length > 0) details.Add((T.ClientAddress, process.Client));
        left.Children.Add(Ui.Details([.. details]));

        Control[] copy = process.Sql.Length > 0 ? [Ui.Button(T.CopySql, () => _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(process.Sql), IconKind.Copy)] : [];
        var right = Ui.Column(8, Ui.Spread(Ui.Line(isActive ? T.CurrentQuery : T.LastQuery, "bold"), copy));
        if (process.Sql.Length > 0)
        {
            right.Children.Add(new Border { Child = new SqlText(Connection.Provider.Dialect, process.Sql) { Name = "ProcessSql" } }.With("code"));
        }
        else right.Children.Add(Ui.Text(process.State == ProcessState.Idle ? "–" : T.NoSqlSeen, "muted"));

        _detail.Content = new DockPanel
        {
            Children =
            {
                new Border { Child = bar }.With("bar").Docked(Dock.Top),
                Ui.Scroll(new Grid { ColumnDefinitions = new("292,16,*"), Margin = new(16, 14), Children = { left, right.At(2) } }),
            },
        };
    }

    private async Task StopAsync(ServerProcess process)
    {
        var connection = Connection;
        if (!connection.CanWrite) return;
        var isActive = process.State == ProcessState.Active;
        var ends = !isActive;
        SqlSession session;
        try
        {
            session = await Tab.SessionAsync(connection);
        }
        catch (Exception error)
        {
            Say("bad", T.CouldNotRefresh, Errors.Describe(error));
            return;
        }
        ServerProcess? next = null;
        Dialog dialog = null!;
        var content = Ui.Column(15);
        if (isActive)
        {
            content.Children.Add(Ui.Column(8,
                Ui.Option(T.CancelQuery, $"{session.StopStatement(process, false)}\n{T.CancelQueryText}", true, () => Choose(false)),
                Ui.Option(T.EndSession, $"{session.StopStatement(process, true)}\n{T.EndSessionText}", false, () => Choose(true))));
        }
        else content.Children.Add(Ui.Column(8, new Border { Child = new SqlText(Connection.Provider.Dialect, session.StopStatement(process, true)) }.With("code"), Ui.Text(T.EndSessionText, "ink2")));
        if (_all.FirstOrDefault(other => process.BlockedBy.Contains(other.Id)) is { } blocker)
        {
            content.Children.Add(Ui.Note("warn", IconKind.Lock, T.StillBlocked, T.StillBlockedText(blocker.Id, NameOf(blocker).ToLowerInvariant(), blocker.InState is { } since ? T.Clock(since) : "–", process.Id),
                Ui.Button(T.SeeSession(blocker.Id), () => { next = blocker; dialog.Close(false); }, name: "SeeBlockerButton")));
        }
        if (connection.Profile.Environment == DatabaseEnvironment.Production) content.Children.Add(Ui.Note("bad", IconKind.TriangleAlert, T.IsProductionTitle(connection.Name), T.IsProductionText));
        var who = new List<string> { $"{connection.Name} ({connection.Address})", process.User };
        if (process.Application.Length > 0) who.Add(process.Application);
        if (process.InState is { } time) who.Add(isActive ? T.RunningFor(T.Clock(time)) : $"{NameOf(process)} {T.Clock(time)}");
        dialog = new(isActive ? T.StopQueryOf(process.Id) : T.EndSessionOf(process.Id), content, isActive ? T.CancelQuery : T.EndSession, width: 540)
        {
            Icon = IconKind.CircleStop,
            Back = T.BackWord,
            IsWarning = true,
            NeedsClick = ends,
            Subtitle = string.Join(" · ", who),
        };
        var accepted = await Window.ShowAsync(dialog);
        if (next != null)
        {
            (_search.Text, _state.SelectedIndex) = ("", 0);
            ShowList();
            _list.Selected = _all.FirstOrDefault(other => other.Id == next.Id);
        }
        if (!accepted) return;
        // While it was asked, the connection can have gone back to only reading, or be now of another server.
        if (!connection.CanWrite || !Tab.IsUsing(session))
        {
            Say("warn", T.StopNotSent, T.StopNotSentText);
            return;
        }
        try
        {
            var stopped = await Ask(() => session.StopAsync(process, ends, Tab.Closed.Token));
            await RefreshAsync();
            if (stopped) Say("ok", ends ? T.SessionEnded(process.Id) : T.QueryStopped(process.Id));
            else Say("warn", T.SessionGone(process.Id));
        }
        catch (Exception error)
        {
            Say("bad", ends ? T.EndSessionOf(process.Id) : T.StopQueryOf(process.Id), Errors.Describe(error));
        }

        void Choose(bool all)
        {
            ends = all;
            if (dialog == null) return;
            dialog.Accept = all ? T.EndSession : T.CancelQuery;
            dialog.NeedsClick = all;
        }
    }
}
