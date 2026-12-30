namespace KinSQL.Core.Sql;

public enum StatementKind
{
    /// <summary>The text only reads. The server still checks it.</summary>
    Read,
    /// <summary>It changes something, or it is not known that it does not.</summary>
    Write,
    Begin,
    Commit,
    Rollback,
}

/// <summary>What a statement does, as far as its text says.</summary>
public sealed record StatementInfo(StatementKind Kind)
{
    /// <summary>Why it cannot run at all.</summary>
    public Refusal? Refusal { get; init; }

    /// <summary>It deletes a whole object, or changes all the rows of a table.</summary>
    public bool IsBroad { get; init; }

    /// <summary>It leaves something in the connection, like a setting or a temporary table, or runs code that is not known.</summary>
    public bool LeavesState { get; init; }

    /// <summary>The server ends the open transaction before running it, and saves what was in it.</summary>
    public bool Commits { get; init; }
}
