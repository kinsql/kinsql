using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Core.Connections;
using KinSQL.Core.Queries;
using KinSQL.Core.Results;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Results;
using KinSQL.Desktop.Shell;

namespace KinSQL.Desktop.Queries;

/// <summary>What one statement of a tab gave.</summary>
/// <param name="start">Where the statement is in the text of the tab.</param>
/// <param name="values">The ones of its parameters, or null if it has none.</param>
public sealed partial class QueryResult(int number, string sql, int start = -1, IReadOnlyList<ParameterValue>? values = null) : ViewModel, IDisposable
{
    public int Start { get; } = start;
    public DateTimeOffset Time { get; } = DateTimeOffset.Now;
    public int Number { get; } = number;
    public string Sql { get; } = sql;
    public string Title => $"{Number}";

    /// <summary>They are only in the memory, to read the rows again. They are forgotten with the result.</summary>
    public IReadOnlyList<ParameterValue>? Values { get; private set; } = values;

    /// <summary>To look at what it does. See <see cref="SqlParameters.Mask"/>.</summary>
    public string Masked(SqlDialect dialect) => Values == null ? Sql : SqlParameters.Mask(Sql, SqlParameters.Find(Sql, dialect.Syntax));

    /// <summary>What a screen reader says.</summary>
    public override string ToString() => $"{Title} {Summary}".Trim();

    /// <summary>The start of the statement, to know which one it is.</summary>
    public string Summary { get; } = string.Join(' ', sql[..Math.Min(sql.Length, 200)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [ObservableProperty] public partial ResultStore? Store { get; set; }
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool HasProblem { get; set; }

    /// <summary>How it ended. It is null while it runs.</summary>
    [ObservableProperty] public partial QueryOutcome? Outcome { get; set; }
    public TimeSpan Elapsed { get; set; }
    public bool IsWrite { get; set; }
    /// <summary>What the server said of the problem, if there was one.</summary>
    public Failure? Failure { get; set; }

    /// <summary>The changes that are not saved. It is null if the rows cannot be edited.</summary>
    [ObservableProperty] public partial RowEdits? Edits { get; set; }
    /// <summary>Why the rows cannot be edited, if the connection allows changes.</summary>
    [ObservableProperty] public partial string EditProblem { get; set; } = "";

    public bool HasEdits => Edits is { Count: > 0 };

    /// <summary>Where the user left the grid.</summary>
    internal GridPlace? Place { get; set; }

    public void Dispose()
    {
        var store = Store;
        Store = null;
        Edits = null;
        Values = null;
        store?.Dispose();
    }
}

/// <summary>Why a statement failed, and what can be done.</summary>
/// <param name="Error">The words of the server.</param>
/// <param name="Place">Where it is in the statement, or null.</param>
/// <param name="Suggestion">A name that looks like the one that does not exist, as it is written in SQL.</param>
/// <param name="Owner">The table that has the suggestion, for a column.</param>
public sealed record Failure(ServerError Error, (int Start, int Length)? Place, string Suggestion = "", string Owner = "");
