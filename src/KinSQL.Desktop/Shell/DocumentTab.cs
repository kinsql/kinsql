using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;

namespace KinSQL.Desktop.Shell;

/// <summary>Anything that has a tab: a query, a table or a page.</summary>
public abstract partial class DocumentTab : ViewModel
{
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial Connection? Connection { get; set; }
    [ObservableProperty] public partial string Schema { get; set; } = "";

    /// <summary>What a screen reader says.</summary>
    public override string ToString() => Title;

    /// <summary>There is something in it that is not saved in the server.</summary>
    [ObservableProperty] public partial bool IsDirty { get; protected set; }

    public abstract IconKind Icon { get; }

    /// <summary>What would be lost by closing it, or null.</summary>
    public virtual string? UnsavedWork() => null;

    /// <summary>Closes what it has open in the server. The next time that it is needed, it is opened again.</summary>
    public virtual Task CloseSessionAsync() => Task.CompletedTask;

    public virtual Task CloseAsync() => CloseSessionAsync();

    // Null after it was closed: a page that was still reading then does not start to listen.
    private List<Action>? _following = [];

    /// <summary>
    /// Listens to something that lives longer than the tab, like its connection, until the tab is closed.
    /// To listen to it in any other way keeps in memory every page that was closed.
    /// </summary>
    internal void Follow(INotifyPropertyChanged source, Action changed)
    {
        if (_following == null) return;
        void Changed(object? sender, PropertyChangedEventArgs e) => changed();
        source.PropertyChanged += Changed;
        _following.Add(() => source.PropertyChanged -= Changed);
    }

    /// <inheritdoc cref="Follow"/>
    internal void FollowList(INotifyCollectionChanged source, Action changed)
    {
        if (_following == null) return;
        void Changed(object? sender, NotifyCollectionChangedEventArgs e) => changed();
        source.CollectionChanged += Changed;
        _following.Add(() => source.CollectionChanged -= Changed);
    }

    /// <summary>It was closed: nothing outside knows about it any more.</summary>
    internal void StopFollowing()
    {
        foreach (var stop in _following ?? []) stop();
        _following = null;
    }

    /// <summary>Has to be called now and then, to show how it goes.</summary>
    public virtual void ShowProgress() { }
}

public enum PageKind { Connections, History, Preferences, Diagram, Statistics, Processes, Plan, Roles, Backups }

/// <summary>A page of the application or a tool. There is only one of each kind for each connection.</summary>
public sealed class PageTab : Tables.StructureTab
{
    public PageTab(Queries.ITabHost host, PageKind kind, Connection? connection, string schema) : base(host, connection)
    {
        Kind = kind;
        Schema = schema;
        Title = T.Page(kind);
    }

    public PageKind Kind { get; }
    public override IconKind Icon => IconOf(Kind);

    /// <summary>What it has to show first, like a page of the preferences.</summary>
    public string Part { get; set; } = "";

    /// <summary>Stops what the page has running.</summary>
    public CancellationTokenSource Closed { get; } = new();

    private string? _unsaved;

    /// <param name="unsaved">What would be lost by closing it, or null.</param>
    public void Keep(string? unsaved) => (_unsaved, IsDirty) = (unsaved, unsaved != null);

    public override string? UnsavedWork() => _unsaved;

    public void Show(string message, bool isProblem) => Say(message, isProblem);

    private readonly SemaphoreSlim _opening = new(1);
    private SqlSession? _session;

    /// <summary>What a tool asks does not make the explorer wait, so it has its own connection to the server.</summary>
    public async Task<SqlSession> SessionAsync(Connection connection)
    {
        await _opening.WaitAsync(Closed.Token);
        try
        {
            return _session ??= await connection.OpenSessionAsync("", Closed.Token);
        }
        finally
        {
            _opening.Release();
        }
    }

    /// <summary>It is still the one of this page: nothing closed it, like another mode or another server would.</summary>
    public bool IsUsing(SqlSession session) => _session == session;

    public override async Task CloseSessionAsync()
    {
        await _opening.WaitAsync();
        var session = _session;
        _session = null;
        _opening.Release();
        if (session != null) await Task.Run(async () => await session.DisposeAsync());
        await base.CloseSessionAsync();
    }

    public override Task CloseAsync()
    {
        Closed.Cancel();
        return base.CloseAsync();
    }

    public static IconKind IconOf(PageKind kind) => kind switch
    {
        PageKind.Connections => IconKind.Server,
        PageKind.History => IconKind.History,
        PageKind.Preferences => IconKind.SlidersVertical,
        PageKind.Diagram => IconKind.Workflow,
        PageKind.Statistics => IconKind.ChartNoAxesColumn,
        PageKind.Processes => IconKind.Activity,
        PageKind.Plan => IconKind.ChartBox,
        PageKind.Roles => IconKind.Users,
        _ => IconKind.Archive,
    };
}
