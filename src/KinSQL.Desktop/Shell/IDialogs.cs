using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Shell;

/// <summary>What has to be asked to the user.</summary>
public interface IDialogs
{
    /// <summary>Asks for the data of a connection. It is null if the user goes back.</summary>
    Task<Profile?> EditProfileAsync(Profile? profile);

    /// <summary>Asks for the password and connects. It stays open while it cannot connect.</summary>
    Task<bool> ConnectAsync(Connection connection);

    Task<string?> AskNameAsync(string title, string name);

    Task<bool> ConfirmAsync(string question, string action);
}
