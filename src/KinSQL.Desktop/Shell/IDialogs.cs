using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Storage;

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

    Task<string?> AskNameAsync(string title, string name);

    Task<bool> ConfirmAsync(string question, string action);
}
