using KinSQL.Core.Structure;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Tables;

/// <summary>A column of a table that does not exist yet.</summary>
public sealed class NewColumn(ColumnDraft column)
{
    public ColumnDraft Column { get; set; } = column;

    /// <summary>The table that it goes to. It is empty if it is not a foreign key.</summary>
    public string Table { get; set; } = "";
    public string TargetColumn { get; set; } = "";
    public string OnUpdate { get; set; } = TableWriter.Actions[0];
    public string OnDelete { get; set; } = TableWriter.Actions[0];
    public bool IsForeign { get; set; }
    public bool HasIndex { get; set; } = true;
}

/// <summary>A table that is being made. Nothing exists until the user creates it.</summary>
public sealed class NewTableTab : StructureTab
{
    public NewTableTab(ITabHost host, Connection connection, string schema) : base(host, connection)
    {
        (Title, Schema) = (T.NewTable, schema);
        Columns = [new(new("id", connection.Provider.Tables.KeyType, false, IsPrimary: true, IsAuto: true))];
    }

    public override IconKind Icon => IconKind.PanelsTopLeft;

    public string Name { get; set; } = "";
    public string Comment { get; set; } = "";
    public List<NewColumn> Columns { get; }

    public void Changed()
    {
        IsDirty = true;
        Message = "";
    }

    /// <summary>What has to run, or null if something is missing.</summary>
    public IReadOnlyList<string>? Statements()
    {
        var name = Name.Trim();
        var columns = Columns.Where(column => column.Column.Name.Length > 0).ToList();
        if (name.Length == 0 || columns.Count == 0 || columns.Exists(column => column.Column.Type.Length == 0 || (column.IsForeign && column.TargetColumn.Length == 0))) return null;
        var writer = Connection!.Provider.Tables;
        var foreign = columns.Where(column => column.IsForeign).ToList();
        var draft = new TableDraft(Schema, name, [.. columns.Select(column => column.Column)])
        {
            Comment = Comment.Trim(),
            ForeignKeys = [.. foreign.Select(column => new ForeignKeyDraft("", [column.Column.Name], new(Schema, column.Table, [column.TargetColumn], column.OnUpdate, column.OnDelete)))],
            Indexes = writer.IndexesForeignKeys ? [] : [.. foreign.Where(column => column.HasIndex).Select(column => new IndexDraft(ChangeForm.NameFor(name, [column.Column.Name], "idx"), [new(column.Column.Name)]))],
        };
        return writer.Create(draft);
    }

    /// <summary>The SQL was seen while it was made. In production it is asked again.</summary>
    public async Task<bool> CreateAsync()
    {
        if (Statements() is not { } statements || Connection is not { } connection) return false;
        return connection.Profile.Environment == DatabaseEnvironment.Production
            ? await ApplyAsync(new(T.CreateTableTitle(Name.Trim()), "", T.CreateTable, connection.Provider.Dialect), statements)
            : await RunSeenAsync(statements);
    }

    public override string? UnsavedWork() => IsWorking ? T.RunningQuestion(Title) : IsDirty ? T.DiscardStructureQuestion(Title) : null;

    public void Done() => IsDirty = false;
}
