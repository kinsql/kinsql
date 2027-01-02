using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Structure;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Tables;

public enum TablePart { Data, Structure, Indexes, Definition, Permissions }

/// <param name="WasRead">The table was already read again to find it.</param>
public sealed record WantedItem(FoundKind Kind, string Name, bool WasRead = false);

/// <summary>Where a tab was opened from, to go back there.</summary>
/// <param name="Before">The one that was seen before that one.</param>
public sealed record TabOrigin(DocumentTab Tab, DocumentTab? Before);

/// <summary>A table or a view: its rows, what it is made of and its SQL.</summary>
public sealed partial class TableTab : StructureTab
{
    /// <summary>How many rows are read each time.</summary>
    public const int PageRows = 1000;

    public TableTab(ITabHost host, Connection connection, SchemaObject item) : base(host, connection)
    {
        (Item, Title, Schema) = (item, item.Name, item.Schema);
        Rows = new QueryTab(host, connection) { Schema = item.Schema, Title = item.Name };
        Rows.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(IsDirty)) ShowDirty(); };
    }

    public SchemaObject Item { get; }
    public bool IsView => Item.Kind == ObjectKind.View;
    public override IconKind Icon => IsFollowed ? IconKind.Link : IsView ? IconKind.Eye : IconKind.PanelsTopLeft;

    /// <summary>
    /// The rows that a foreign key joins to a row of another tab. It is never the tab of the whole table, so that one keeps what it has.
    /// </summary>
    public bool IsFollowed { get; init; }

    /// <summary>The tab of that row, while it is open.</summary>
    [ObservableProperty] public partial TabOrigin? Origin { get; set; }

    /// <summary>Reads its rows and saves their changes, like any other query.</summary>
    public QueryTab Rows { get; }

    [ObservableProperty] public partial TablePart Part { get; set; }

    /// <summary>What has to be selected when its part is seen, and then it is null again.</summary>
    [ObservableProperty] public partial WantedItem? Wanted { get; set; }

    /// <summary>What it has. It is null until it is read.</summary>
    [ObservableProperty] public partial TableDetails? Details { get; private set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; }

    /// <summary>Why it could not be read.</summary>
    [ObservableProperty] public partial string Problem { get; private set; } = "";

    /// <summary>The changes of its columns. It is null until it is read.</summary>
    public StructureDraft? Draft { get; private set; }

    public string FullName => Connection!.Provider.Tables.NameOf(Item.Schema, Item.Name);

    /// <summary>Reads what the table has, if it is not known yet.</summary>
    public async Task LoadAsync(bool again = false)
    {
        if (IsLoading || (Details != null && !again) || Connection is not { } connection) return;
        (IsLoading, Problem) = (true, "");
        try
        {
            if (!connection.IsConnected && !await Host.ConnectAsync(connection)) Problem = T.NotConnectedYet;
            else if (connection.Catalog is { } catalog)
            {
                if (again) catalog.Forget();
                var details = await catalog.InspectAsync(Item);
                Draft = new(details);
                Details = details;
            }
        }
        catch (Exception error)
        {
            Problem = Errors.Describe(error);
        }
        finally
        {
            IsLoading = false;
            ShowDirty();
        }
    }

    // Its rows

    public List<RowFilter> Filters { get; } = [];
    public RowOrder? Order { get; private set; }
    public long Offset { get; private set; }

    /// <summary>How many rows the server thinks that there are.</summary>
    [ObservableProperty] public partial long? Estimate { get; private set; }

    /// <summary>There are more rows after the ones that were read.</summary>
    public bool HasMore => Rows.Selected?.Store is { RowCount: >= PageRows };

    private IReadOnlyList<string> Key => Details?.Constraints.FirstOrDefault(constraint => constraint.Kind == ConstraintKind.Primary)?.Columns ?? [];

    /// <summary>Reads the rows with the filters and the order that there are now.</summary>
    public async Task ReadRowsAsync(long offset = 0)
    {
        await LoadAsync();
        if (Details is not { } details || Connection is not { } connection || Rows.IsRunning) return;
        string sql;
        try
        {
            sql = Sql(PageRows, offset);
        }
        catch (FormatException)
        {
            Rows.Status = T.WrongFilter;
            return;
        }
        // If the user keeps the changes, what is seen is still the old page.
        if (Rows.HasEdits && !await Host.Dialogs.ConfirmAsync(T.DiscardEditsQuestion(Rows.EditCount), T.DiscardEdits)) return;
        Rows.DiscardEdits();
        Offset = offset;
        Rows.Document.Text.Text = sql;
        _ = EstimateAsync(connection);
        await Rows.RunAllAsync();
    }

    /// <summary>What reads the rows, with the filters and the order that there are now.</summary>
    /// <param name="limit">Null is all of them.</param>
    public string Sql(int? limit = null, long offset = 0) => TableRows.Select(Connection!.Provider.Dialect, FullName, Details?.Columns ?? [], Filters, Order, limit == null ? [] : Key, limit, offset);

    private async Task EstimateAsync(Connection connection)
    {
        try
        {
            if (!IsView && connection.Catalog is { } catalog) Estimate = await catalog.EstimateRowsAsync(Item.Schema, Item.Name);
        }
        catch (Exception)
        {
            // It is only to have an idea.
        }
    }

    /// <summary>The first time up, then down, and then as it was.</summary>
    public Task SortAsync(string column)
    {
        var old = Order;
        Order = Order?.Column != column ? new(column) : Order.IsDescending ? null : new(column, true);
        return ReadAgainAsync(() => Order = old);
    }

    public Task AddFilterAsync(RowFilter filter)
    {
        Filters.Add(filter);
        return ReadAgainAsync(() => Filters.Remove(filter));
    }

    public Task RemoveFilterAsync(RowFilter filter)
    {
        var at = Filters.IndexOf(filter);
        if (at < 0) return Task.CompletedTask;
        Filters.RemoveAt(at);
        return ReadAgainAsync(() => Filters.Insert(at, filter));
    }

    /// <param name="undo">If the user goes back, what is said has to be what is seen.</param>
    private async Task ReadAgainAsync(Action undo)
    {
        var before = Rows.Selected;
        await ReadRowsAsync();
        if (Rows.Selected == before) undo();
        ShowFilters();
    }

    /// <summary>Starts with these filters. It has to be done before its rows are read.</summary>
    public void StartWith(IReadOnlyList<RowFilter> filters)
    {
        Filters.AddRange(filters);
        ShowFilters();
    }

    /// <summary>Several tabs can be of the same table, so their titles say which rows they have.</summary>
    private void ShowFilters()
    {
        const int Most = 40;
        var values = string.Join(", ", Filters.Where(filter => filter.Literal != null).Select(filter => Results.ResultGrid.Cells.OneLine(filter.Value)));
        if (IsFollowed) Title = values.Length == 0 ? Item.Name : $"{Item.Name} · {(values.Length > Most ? string.Concat(values.AsSpan(0, Most), "…") : values)}";
        OnPropertyChanged(nameof(Filters));
    }

    // Its columns

    /// <summary>The draft has other changes than before.</summary>
    public void DraftChanged() => ShowDirty();

    public void DiscardDraft()
    {
        if (Details is not { } details) return;
        Draft = new(details);
        ShowDirty();
        OnPropertyChanged(nameof(Draft));
    }

    public async Task SaveDraftAsync()
    {
        if (Draft is not { Count: > 0 and var count } draft || Connection is not { } connection) return;
        var statements = draft.Statements(connection.Provider.Tables, Item.Schema, Item.Name);
        if (await ApplyAsync(new(T.ReviewCount(count), "", T.ApplyChanges(count), connection.Provider.Dialect) { IsDanger = draft.Columns.Exists(column => column.IsDeleted) }, statements)) await ReadStructureAgainAsync();
    }

    /// <summary>Runs a change that is not in the draft, like a new index.</summary>
    public async Task<bool> ChangeAsync(string title, string action, IReadOnlyList<string> statements, bool isDanger = false)
    {
        if (Connection is not { } connection || !await ApplyAsync(new(title, "", action, connection.Provider.Dialect) { IsDanger = isDanger }, statements)) return false;
        await ReadStructureAgainAsync();
        return true;
    }

    /// <summary>Drops it. The user already wrote its name.</summary>
    public async Task<bool> DropAsync(string statement)
    {
        await Rows.CloseSessionAsync();
        return await base.RunSeenAsync([statement]);
    }

    public override async Task<bool> RunSeenAsync(IReadOnlyList<string> statements)
    {
        if (!await base.RunSeenAsync(statements)) return false;
        await ReadStructureAgainAsync();
        return true;
    }

    /// <param name="sql">The whole text of the view.</param>
    public async Task<bool> ReplaceViewAsync(string sql)
    {
        if (Connection is not { } connection || !await ApplyAsync(new(T.SaveViewTitle(Item.Name), "", T.SaveView, connection.Provider.Dialect), connection.Provider.Tables.ReplaceView(Item.Schema, Item.Name, sql))) return false;
        HasNewText = false;
        await ReadStructureAgainAsync();
        await ShowRowsAsync();
        return true;
    }

    private async Task ReadStructureAgainAsync()
    {
        await LoadAsync(again: true);
        // The rows that are here have the old columns.
        _isOld = true;
    }

    private bool _isOld;

    /// <summary>The rows that are here are not good any more.</summary>
    public void ReadRowsLater() => _isOld = true;

    /// <summary>Reads the rows if they were never read, or if the table is different now.</summary>
    public async Task ShowRowsAsync()
    {
        if (Rows.IsRunning || (!_isOld && Rows.Results.Count > 0)) return;
        _isOld = false;
        await ReadRowsAsync(Offset);
    }

    // The text of a view

    /// <summary>The text of the view was changed and it is not saved.</summary>
    public bool HasNewText
    {
        get;
        set
        {
            field = value;
            ShowDirty();
        }
    }

    private void ShowDirty() => IsDirty = Rows.IsDirty || Draft is { Count: > 0 } || HasNewText;

    public override string? UnsavedWork() => Rows.UnsavedWork() ?? (IsWorking ? T.RunningQuestion(Title) : Draft is { Count: > 0 } || HasNewText ? T.DiscardStructureQuestion(Title) : null);

    public override void ShowProgress() => Rows.ShowProgress();

    public override async Task CloseSessionAsync()
    {
        await base.CloseSessionAsync();
        await Rows.CloseSessionAsync();
    }

    public override async Task CloseAsync()
    {
        await base.CloseAsync();
        await Rows.CloseAsync();
    }
}
