using KinSQL.Core.Connections;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Transfer;

namespace KinSQL.Desktop.Shell;

/// <summary>What has to be asked to the user.</summary>
public interface IDialogs
{
    /// <summary>Asks for the data of a connection. It is null if the user goes back.</summary>
    Task<Profile?> EditProfileAsync(Profile? profile);

    /// <summary>Shows what is going to run and asks for it.</summary>
    /// <param name="isDanger">It is production, or it changes a whole table.</param>
    Task<bool> ConfirmSqlAsync(string question, string sql, string action, bool isDanger);

    /// <summary>
    /// Asks for passwords and tries them. It stays open while they do not work.
    /// </summary>
    /// <param name="known">The ones that are already known.</param>
    /// <param name="problem">Why it is asked, if it was tried before.</param>
    /// <param name="attempt">Gives what went wrong, or null.</param>
    Task<bool> AskSecretsAsync(string title, IReadOnlyList<NeededSecret> needed, IReadOnlyDictionary<string, string> known, bool canSave, string problem,
        Func<IReadOnlyDictionary<string, string>, bool, CancellationToken, Task<string?>> attempt);

    /// <summary>Asks for the format and the place of a file.</summary>
    /// <param name="table">Where its rows could be inserted later, as it is written in SQL.</param>
    Task<ExportChoice?> AskExportAsync(string name, string table);

    /// <summary>Asks what to do with an error.</summary>
    /// <param name="canUndo">If not, all or nothing is not possible.</param>
    Task<ImportPolicy?> AskPolicyAsync(string question, bool canUndo, bool isDanger);

    Task<CsvChoice?> AskCsvAsync(string question, string path, TableInfo table, bool isDanger);

    /// <param name="extensions">Like *.csv.</param>
    Task<string?> PickFileAsync(string title, params IReadOnlyList<string> extensions);

    Task<string?> AskNameAsync(string title, string name);

    Task<bool> ConfirmAsync(string question, string action);
}
