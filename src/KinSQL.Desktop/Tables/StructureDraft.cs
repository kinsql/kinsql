using KinSQL.Core.Connections;
using KinSQL.Core.Structure;

namespace KinSQL.Desktop.Tables;

/// <summary>A column, and what the user wants it to be.</summary>
public sealed class ColumnRow(TableColumn? old, ColumnDraft now)
{
    /// <summary>As it is in the server. It is null if it is new.</summary>
    public TableColumn? Old { get; } = old;
    public ColumnDraft Now { get; set; } = now;
    public bool IsDeleted { get; set; }

    public bool IsChanged => Old != null && !IsDeleted && Now != Same(Old);

    public static ColumnDraft Same(TableColumn column) => new(column.Name, column.Type, column.IsNullable, column.Default ?? "", column.Comment, IsAuto: column.IsAuto);
}

/// <summary>The changes to a table that are not saved yet.</summary>
public sealed class StructureDraft
{
    private readonly TableDetails _table;

    public StructureDraft(TableDetails table)
    {
        _table = table;
        Comment = table.Comment;
        Columns = [.. table.Columns.Select(column => new ColumnRow(column, ColumnRow.Same(column)))];
    }

    public List<ColumnRow> Columns { get; }
    public string Comment { get; set; }

    public int Count => Columns.Count(column => column.Old == null || column.IsDeleted || column.IsChanged) + (Comment == _table.Comment ? 0 : 1);

    public ColumnRow Add(string type)
    {
        var number = Columns.Count + 1;
        while (Columns.Exists(column => column.Now.Name == $"column_{number}")) number++;
        var row = new ColumnRow(null, new($"column_{number}", type));
        Columns.Add(row);
        return row;
    }

    /// <summary>A new one goes away. Another one is marked, or not any more if it was.</summary>
    public void Delete(ColumnRow row)
    {
        if (row.Old == null) Columns.Remove(row);
        else row.IsDeleted = !row.IsDeleted;
    }

    /// <summary>What has to run. First what is dropped, so that its name can be used again.</summary>
    public List<string> Statements(TableWriter writer, string schema, string table)
    {
        var statements = new List<string>();
        foreach (var column in Columns.Where(column => column.IsDeleted)) statements.Add(writer.DropColumn(schema, table, column.Old!.Name));
        foreach (var column in Columns.Where(column => column.IsChanged)) statements.AddRange(writer.ChangeColumn(schema, table, column.Old!, column.Now));
        foreach (var column in Columns.Where(column => column.Old == null)) statements.AddRange(writer.AddColumn(schema, table, column.Now));
        if (Comment != _table.Comment) statements.Add(writer.CommentTable(schema, table, Comment));
        return statements;
    }
}
