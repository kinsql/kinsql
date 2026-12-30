using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;

namespace KinSQL.Desktop.Shell;

/// <summary>Anything that has a tab: a query, a table or a page.</summary>
public abstract partial class DocumentTab : ViewModel
{
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial Connection? Connection { get; set; }
    [ObservableProperty] public partial string Schema { get; set; } = "";

    /// <summary>There is something in it that is not saved in the server.</summary>
    [ObservableProperty] public partial bool IsDirty { get; protected set; }

    public abstract IconKind Icon { get; }

    /// <summary>What would be lost by closing it, or null.</summary>
    public virtual string? UnsavedWork() => null;

    /// <summary>Closes what it has open in the server. The next time that it is needed, it is opened again.</summary>
    public virtual Task CloseSessionAsync() => Task.CompletedTask;

    public virtual Task CloseAsync() => CloseSessionAsync();

    /// <summary>Has to be called now and then, to show how it goes.</summary>
    public virtual void ShowProgress() { }
}

public enum PageKind { Connections, History, Preferences, Diagram, Statistics, Processes, Plan, Roles, Backups }

/// <summary>A page of the application or a tool. There is only one of each kind for each connection.</summary>
public sealed class PageTab : DocumentTab
{
    public PageTab(PageKind kind, Connection? connection, string schema)
    {
        Kind = kind;
        (Connection, Schema) = (connection, schema);
        Title = T.Page(kind);
    }

    public PageKind Kind { get; }
    public override IconKind Icon => IconOf(Kind);

    /// <summary>What it has to show first, like a page of the preferences.</summary>
    public string Part { get; set; } = "";

    /// <summary>Stops what the page has running.</summary>
    public CancellationTokenSource Closed { get; } = new();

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
