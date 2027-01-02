using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Transfer;

namespace KinSQL.Desktop.Shell;

public enum ReviewAnswer
{
    No,
    Yes,
    /// <summary>The user wants to have it in the editor, and to run it from there or not.</summary>
    Open,
}

/// <summary>SQL that changes something, to look at it before it runs.</summary>
/// <param name="Action">What the button says.</param>
public sealed record ReviewRequest(string Title, string Sql, string Action, SqlDialect Dialect)
{
    /// <summary>What happens if a part of it fails.</summary>
    public string Subtitle { get; init; } = "";
    /// <summary>Its name, if it is a production database.</summary>
    public string Production { get; init; } = "";
    /// <summary>Something to know before, and what it is about.</summary>
    public (string Title, string Text) Note { get; init; }
    /// <summary>It cannot be undone.</summary>
    public bool IsDanger { get; init; }
}

/// <summary>Some foreign keys, to choose one.</summary>
/// <param name="Load">Gives them. If the user goes back before, it is told to stop.</param>
/// <param name="Note">What may be missing in the list.</param>
public sealed record LinkRequest(string Title, string Subtitle, Func<CancellationToken, Task<IReadOnlyList<RowLink>>> Load, string Empty, string Note = "");

/// <summary>The values that a run needs.</summary>
/// <param name="Known">All the parameters, with what was written the last time.</param>
/// <param name="Dialect">It can refuse a value that it would change.</param>
/// <param name="Action">What the button says.</param>
public sealed record ParametersRequest(IReadOnlyList<ParameterValue> Known, SqlDialect Dialect, string Connection, bool IsProduction, string Action);

/// <summary>What has to be asked to the user.</summary>
public interface IDialogs
{
    /// <summary>Asks for the data of a connection. It is null if the user goes back.</summary>
    Task<ProfileAnswer?> EditProfileAsync(ProfileRequest request);

    /// <summary>Shows what is going to run and asks for it.</summary>
    /// <param name="isDanger">It is production, or it changes a whole table.</param>
    Task<bool> ConfirmSqlAsync(string question, string sql, string action, bool isDanger, string title = "");

    /// <summary>Asks for the values of the parameters before anything runs.</summary>
    /// <returns>All of them, or null if the user goes back.</returns>
    Task<IReadOnlyList<ParameterValue>?> AskParametersAsync(ParametersRequest request);

    /// <summary>Asks for a snippet.</summary>
    /// <param name="check">Gives why it cannot be saved, or null.</param>
    /// <returns>It is null if the user goes back.</returns>
    Task<Snippet?> EditSnippetAsync(Snippet snippet, Func<Snippet, string?> check);

    /// <summary>Shows the changes that are going to be saved.</summary>
    Task<ReviewAnswer> ReviewAsync(ReviewRequest request);

    /// <summary>Asks before an UPDATE or a DELETE that has no condition.</summary>
    /// <param name="canUndo">It can run in a transaction, that the user saves or undoes later.</param>
    /// <param name="estimate">How many rows it has, more or less.</param>
    Task<WriteAnswer> ConfirmWholeTableAsync(string word, string table, string sql, Connection connection, bool canUndo, Func<Task<long?>> estimate);

    /// <summary>
    /// Asks for passwords and tries them. It stays open while they do not work.
    /// </summary>
    /// <param name="known">The ones that are already known.</param>
    /// <param name="problem">Why it is asked, if it was tried before.</param>
    /// <param name="attempt">Gives what went wrong, or null.</param>
    Task<bool> AskSecretsAsync(string title, IReadOnlyList<NeededSecret> needed, IReadOnlyDictionary<string, string> known, bool canSave, string problem,
        Func<IReadOnlyDictionary<string, string>, bool, CancellationToken, Task<string?>> attempt);

    /// <summary>Asks for the format and the place of a file.</summary>
    Task<ExportChoice?> AskExportAsync(ExportRequest request);

    /// <summary>Asks what to do with an error.</summary>
    /// <param name="canUndo">If not, all or nothing is not possible.</param>
    Task<ImportPolicy?> AskPolicyAsync(string question, bool canUndo, bool isDanger);

    /// <summary>Asks how to read a CSV and where its values go.</summary>
    Task<CsvChoice?> AskCsvAsync(CsvRequest request);

    /// <summary>Plans a transfer to another table and checks it. It writes nothing, so there is nothing to answer.</summary>
    Task CheckTransferAsync(TransferRequest request);

    /// <param name="extensions">Like *.csv.</param>
    Task<string?> PickFileAsync(string title, params IReadOnlyList<string> extensions);

    /// <summary>Asks which foreign key to follow. It is null if the user goes back.</summary>
    Task<RowLink?> ChooseLinkAsync(LinkRequest request);

    Task<string?> AskNameAsync(string title, string name);

    Task<bool> ConfirmAsync(string question, string action);
}
