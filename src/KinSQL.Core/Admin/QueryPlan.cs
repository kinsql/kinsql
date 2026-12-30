namespace KinSQL.Core.Admin;

/// <summary>What a step does, more or less, to give it an icon.</summary>
public enum PlanKind { Other, Scan, IndexScan, Join, Sort, Group, Limit, Filter }

/// <summary>A step of how the server runs a query. Its numbers are for each loop, as the server gives them.</summary>
/// <param name="Operation">As the server calls it, like Seq Scan.</param>
/// <param name="Detail">What it works with: a table, an index or some columns.</param>
public sealed record PlanNode(PlanKind Kind, string Operation, string Detail)
{
    /// <summary>Milliseconds, with the ones of the steps that are inside it.</summary>
    public double? Time { get; init; }
    public double? Rows { get; init; }
    public double? EstimatedRows { get; init; }
    public double? Loops { get; init; }
    public double? Cost { get; init; }

    /// <summary>The rows that were read and did not meet the condition.</summary>
    public double? Discarded { get; init; }
    public string Table { get; init; } = "";
    public string Index { get; init; } = "";

    /// <summary>What finds the rows in the index, or what joins two sides. It is SQL.</summary>
    public string Match { get; init; } = "";

    /// <summary>What the rows have to meet after they are read. It is SQL.</summary>
    public string Filter { get; init; } = "";
    public IReadOnlyList<PlanNode> Children { get; init; } = [];

    /// <summary>It and all the steps that are inside it.</summary>
    public IEnumerable<PlanNode> All() => Children.SelectMany(child => child.All()).Prepend(this);
}

/// <param name="IsMeasured">The query ran, so there are real numbers.</param>
/// <param name="Text">As the server gave it.</param>
public sealed record QueryPlan(IReadOnlyList<PlanNode> Roots, bool IsMeasured, string Text)
{
    /// <summary>Milliseconds to choose the plan, if the server says it.</summary>
    public double? Planning { get; init; }
    public double? Execution { get; init; }
}
