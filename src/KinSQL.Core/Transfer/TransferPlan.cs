using KinSQL.Core.Connections;
using KinSQL.Core.Sql;
using KinSQL.Core.Structure;

namespace KinSQL.Core.Transfer;

/// <summary>Which server and database a session is really using, whatever its connection is called.</summary>
/// <param name="Server">What the server says of itself. For a file, it is its path.</param>
/// <param name="Account">The one that the server uses for the permissions. It is empty if it has none.</param>
/// <param name="Started">When it started, in seconds, if that is needed to tell it from a copy of it. Two readings can differ in some of them.</param>
public sealed record ServerPlace(string Server, string Database, string Account, long Started = 0)
{
    public bool IsSame(ServerPlace other) => Server == other.Server && Database == other.Database && Math.Abs(Started - other.Started) <= 5;
}

/// <summary>Why nothing can be inserted in a table.</summary>
public enum TargetProblem
{
    None,
    View,
    /// <summary>It is something else, like a table of another server.</summary>
    NotATable,
    /// <summary>The server, or its file, does not admit changes.</summary>
    ReadOnlyServer,
    /// <summary>The sessions of this account or of this database only read.</summary>
    ReadOnlyAccount,
    NoPermission,
}

/// <summary>A table where rows could go, and all that is known about it without writing.</summary>
/// <param name="Types">What each of its columns admits.</param>
public sealed record TransferTarget(SchemaObject Item, ServerPlace Place, TableInfo Table, TableDetails Details, IReadOnlyList<ColumnType> Types)
{
    public TargetProblem Problem { get; init; }

    /// <summary>The triggers and rules that an INSERT would run, that the account can see.</summary>
    public IReadOnlyList<string> Triggers { get; init; } = [];

    /// <summary>Its key takes as equal texts that are not, like the ones that only differ in the case.</summary>
    public IReadOnlySet<string> LooseColumns { get; init; } = new HashSet<string>();

    /// <summary>The ones that do not take a value, because the database always gives it, or because the account cannot.</summary>
    public IReadOnlySet<string> ClosedColumns { get; init; } = new HashSet<string>();

    /// <summary>A NULL in a column with automatic numbers gets the next one.</summary>
    public bool NullGetsNumber { get; init; }

    /// <summary>The next automatic number does not take into account the ones that are inserted.</summary>
    public bool CounterStays { get; init; }

    /// <summary>It has rules that say which rows each account can insert.</summary>
    public bool HasRowPolicies { get; init; }

    public bool CanTake(TableColumn column) => !column.IsGenerated && !ClosedColumns.Contains(column.Name);

    public bool NeedsValue(TableColumn column) => !column.IsNullable && !(column.IsAuto && NullGetsNumber);

    /// <summary>It gets no value from anywhere, and it needs one. Only a trigger could give it.</summary>
    public static bool IsMissed(TableColumn column) => column is { IsNullable: false, IsAuto: false, IsGenerated: false, Default: null };
}

/// <summary>A column of what is read.</summary>
/// <param name="IsOfTable">Its type is whole. The one of a result has no lengths.</param>
public sealed record TransferColumn(string Name, string Type, bool MayBeNull = true, bool IsOfTable = false)
{
    public static TransferColumn Of(TableColumn column) => new(column.Name, column.Type, column.IsNullable, true);
    public static TransferColumn Of(Results.ResultColumn column) => new(column.Name, column.TypeName);
}

public enum PlanProblem { None, NoColumns, ColumnTwice, ColumnIsClosed, CannotConvert, LossNotAccepted }

/// <summary>What goes where, and what is done with the rows that fail. Nothing of it is written by this version.</summary>
public sealed class TransferPlan
{
    private readonly TransferTarget _target;

    /// <param name="columns">For each column of the source, where it goes, or null if it is left out.</param>
    /// <param name="accepted">For each column of the source, whether the user accepted what it loses.</param>
    public TransferPlan(SqlDialect dialect, IReadOnlyList<TransferColumn> source, TransferTarget target, IReadOnlyList<TableColumn?> columns, IReadOnlyList<bool> accepted)
    {
        if (columns.Count != source.Count || accepted.Count != source.Count) throw new ArgumentException("There is one for each column of the source", nameof(columns));
        (Dialect, Source, _target, Columns, Accepted) = (dialect, source, target, columns, accepted);
        Types = [.. source.Select(column => dialect.TypeOf(column.Type, !column.IsOfTable))];
        Fits = [.. columns.Select((column, i) => column == null ? null : ColumnFit.Of(Types[i], TypeOf(column), source[i].MayBeNull, target.NeedsValue(column)))];
    }

    public SqlDialect Dialect { get; }
    public IReadOnlyList<TransferColumn> Source { get; }
    public TransferTarget Target => _target;
    public IReadOnlyList<TableColumn?> Columns { get; }
    public IReadOnlyList<bool> Accepted { get; }

    /// <summary>Of each column of the source.</summary>
    internal IReadOnlyList<ColumnType> Types { get; }

    /// <summary>Whether each column fits where it goes, or null if it is left out.</summary>
    public IReadOnlyList<ColumnFit?> Fits { get; }

    /// <summary>The columns of the destination that get nothing from the source.</summary>
    public IEnumerable<TableColumn> Others => _target.Table.Columns.Where(column => !Columns.Contains(column));

    internal ColumnType TypeOf(TableColumn column) => _target.Types[_target.Table.Columns.Index().First(known => known.Item.Name == column.Name).Index];

    /// <summary>Each column goes to the one that has its name. The ones that cannot take a value are not chosen.</summary>
    public static IReadOnlyList<TableColumn?> Match(IReadOnlyList<TransferColumn> source, TransferTarget target)
    {
        var used = new HashSet<string>();
        return [.. source.Select(column => Find(column.Name, StringComparison.Ordinal) ?? Find(column.Name, StringComparison.OrdinalIgnoreCase)).Select(column => column != null && used.Add(column.Name) ? column : null)];

        TableColumn? Find(string name, StringComparison comparison) => target.Table.Columns.FirstOrDefault(column => column.Name.Equals(name, comparison) && target.CanTake(column));
    }

    /// <summary>The first thing that has to be decided before going on, and the column of the destination that it is about.</summary>
    public (PlanProblem Problem, string Column) FindProblem()
    {
        if (!Columns.Any(column => column != null)) return (PlanProblem.NoColumns, "");
        if (Columns.OfType<TableColumn>().GroupBy(column => column.Name).FirstOrDefault(group => group.Count() > 1) is { } twice) return (PlanProblem.ColumnTwice, twice.Key);
        for (var i = 0; i < Columns.Count; i++)
        {
            if (Columns[i] is not { } column) continue;
            if (!_target.CanTake(column)) return (PlanProblem.ColumnIsClosed, column.Name);
            if (Fits[i]!.Kind == FitKind.Impossible) return (PlanProblem.CannotConvert, column.Name);
            if (Fits[i]!.Kind == FitKind.Loses && !Accepted[i]) return (PlanProblem.LossNotAccepted, column.Name);
        }
        return default;
    }

    /// <summary>The query that reads the table of the source. What goes nowhere is not read, and a NULL keeps its place.</summary>
    public string Select(SchemaObject table) =>
        $"SELECT {string.Join(", ", Source.Select((column, i) => Columns[i] == null ? $"NULL AS {Dialect.Write(column.Name)}" : Dialect.Write(column.Name)))} FROM {Dialect.Write(table.Schema)}.{Dialect.Write(table.Name)}";
}
