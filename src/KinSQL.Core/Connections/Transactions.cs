namespace KinSQL.Core.Connections;

public enum TransactionState
{
    /// <summary>Each statement is saved when it ends.</summary>
    None,
    /// <summary>Nothing is saved until the user says so.</summary>
    Open,
    /// <summary>The server undid it, or it will, because the connection was lost. Nothing of it was saved.</summary>
    Lost,
    /// <summary>A statement ended it from inside, for example a procedure with a COMMIT.</summary>
    Ended,
}

/// <summary>The transaction ended without the user asking for it. Nothing else runs until the user knows.</summary>
public sealed class TransactionLostException(TransactionState state, Exception? cause = null)
    : Exception($"The transaction is not open any more: {state}. {cause?.Message}".TrimEnd(), cause)
{
    public TransactionState State { get; } = state;
}

/// <summary>The server refused to save the transaction.</summary>
/// <param name="isOpen">If not, the server undid it.</param>
public sealed class CommitFailedException(bool isOpen, Exception cause) : Exception(cause.Message, cause)
{
    public bool IsOpen { get; } = isOpen;
}

/// <summary>It failed and it was undone, but not in the tables that cannot undo.</summary>
public sealed class NotUndoneException(Exception cause) : Exception(cause.Message, cause);

/// <summary>The connection was lost, and with it the settings or the temporary tables that a statement had left in it.</summary>
public sealed class StateLostException(Exception? cause) : Exception("The connection was lost, with its settings and temporary tables", cause);

/// <summary>A change to one row of a table.</summary>
/// <param name="Sql">Makes the change.</param>
/// <param name="Check">Locks the row and reads it as it is now. It is null for a new row.</param>
/// <param name="Original">The cells that <paramref name="Check"/> has to give, as <see cref="Results.RowWriter"/> writes them.</param>
/// <param name="Columns">The names of those cells.</param>
public sealed record RowEdit(string Sql, string? Check, ReadOnlyMemory<byte> Original, IReadOnlyList<string> Columns)
{
    /// <summary>To see how the server kept the new values. It is null if the row could not be found again.</summary>
    public WrittenRow? Written { get; init; }
}

/// <param name="Read">Reads the values of the row, in the same order.</param>
public sealed record WrittenRow(string Read, IReadOnlyList<(string Column, string? Value)> Values);

/// <summary>A value that the server keeps in another way than it was written.</summary>
/// <param name="Index">Which one of the edits.</param>
public sealed record KeptValue(int Index, string Column, string? Written, string? Kept)
{
    /// <summary>1.50 and 1.5 are the same number.</summary>
    public static bool IsSame(string? written, string? kept) =>
        written == kept || (written != null && kept != null && (written.Equals(kept, StringComparison.OrdinalIgnoreCase) && written.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            || (Plain(written) is { } a && Plain(kept) is { } b && a == b)));

    /// <summary>A number without the zeros that say nothing, or null if it is not written only with digits.</summary>
    private static string? Plain(string text)
    {
        var isNegative = text.StartsWith('-');
        var digits = isNegative || text.StartsWith('+') ? text[1..] : text;
        var parts = digits.Split('.');
        if (digits.Length == 0 || parts.Length > 2 || parts.Any(part => part.AsSpan().ContainsAnyExceptInRange('0', '9'))) return null;
        var whole = parts[0].TrimStart('0');
        var rest = parts.Length == 2 ? parts[1].TrimEnd('0') : "";
        return whole.Length + rest.Length == 0 ? "0" : $"{(isNegative ? "-" : "")}{whole}.{rest}";
    }
}

public enum ConflictReason
{
    /// <summary>The row is not there any more, or its key changed.</summary>
    Gone,
    /// <summary>Somebody changed the row after it was read.</summary>
    Changed,
    /// <summary>The change would not affect exactly one row.</summary>
    NotOneRow,
}

/// <summary>An edit did not find what the user saw. All the edits were undone.</summary>
/// <param name="index">Which one of the edits.</param>
/// <param name="detail">The column that changed, or the number of rows.</param>
public sealed class EditConflictException(int index, ConflictReason reason, string detail = "") : Exception($"Edit {index + 1}: {reason} {detail}".TrimEnd())
{
    public int Index { get; } = index;
    public ConflictReason Reason { get; } = reason;
    public string Detail { get; } = detail;
}
