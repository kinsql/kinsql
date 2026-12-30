using System.Net.Sockets;
using System.Security.Authentication;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Ssh;
using KinSQL.Desktop.Storage;
using Renci.SshNet.Common;

namespace KinSQL.Desktop.Connections;

/// <summary>What has to be written or corrected in a connection that did not open.</summary>
public enum ProblemPlace { None, Server, Login, Database, Certificates, Tunnel }

/// <param name="Title">What happened.</param>
/// <param name="Answer">What the server or the system said, with its own words.</param>
/// <param name="Advice">What can be done.</param>
public sealed record ConnectionProblem(string Title, string Answer, string Advice, ProblemPlace Place)
{
    /// <param name="profile">The connection that did not open.</param>
    public static ConnectionProblem Of(Exception error, Profile profile)
    {
        var t = Texts.Current;
        var provider = Providers.Find(profile.Provider);
        var answer = Errors.Describe(error);
        for (var at = error; at != null; at = at.InnerException)
        {
            if (provider.Explain(at) is { Kind: ErrorKind.WrongLogin or ErrorKind.MissingDatabase or ErrorKind.Denied } explained)
            {
                var said = explained.Code.Length > 0 ? $"{explained.Code} · {explained.Message}" : explained.Message;
                return explained.Kind switch
                {
                    ErrorKind.WrongLogin => new(t.LoginRefused(profile.User), said, t.LoginRefusedAdvice, ProblemPlace.Login),
                    ErrorKind.MissingDatabase => new(t.NoDatabase(profile.Database), said, t.NoDatabaseAdvice, ProblemPlace.Database),
                    _ => new(t.DatabaseDenied(profile.User), said, t.DatabaseDeniedAdvice, ProblemPlace.Database),
                };
            }
            switch (at)
            {
                case ChangedHostException: return new(t.HostChangedTitle, answer, t.HostChangedAdvice, ProblemPlace.Tunnel);
                case SshAuthenticationException or SshPassPhraseNullOrEmptyException: return new(t.TunnelRefused, answer, t.TunnelRefusedAdvice, ProblemPlace.Tunnel);
                case AuthenticationException: return new(t.CertificateRefused, answer, t.CertificateRefusedAdvice, ProblemPlace.Certificates);
                // The drivers only say it with words.
                case var _ when at.Message.Contains("SSL", StringComparison.Ordinal) && at.Message.Contains("support", StringComparison.Ordinal):
                    return new(t.NoEncryption, answer, t.NoEncryptionAdvice, ProblemPlace.Certificates);
                case SocketException or TimeoutException or SshOperationTimeoutException:
                    var hop = profile.Options.Hops.Count > 0 ? profile.Options.Hops[0] : null;
                    return new(t.NoAnswer(hop == null ? $"{profile.Host}:{profile.Port}" : $"{hop.Host}:{hop.Port}"), answer, t.NoAnswerAdvice, hop == null ? ProblemPlace.Server : ProblemPlace.Tunnel);
                case SshException: return new(t.TunnelFailed, answer, "", ProblemPlace.Tunnel);
            }
        }
        return new(t.DidNotConnect, answer, "", ProblemPlace.None);
    }
}

/// <summary>What happened when a connection was tried.</summary>
public sealed record ConnectionCheck
{
    /// <summary>It is empty if it did not open.</summary>
    public string Version { get; init; } = "";
    public bool IsEncrypted { get; init; }
    public ConnectionProblem? Problem { get; init; }
    /// <summary>Somebody has to say whether this SSH server can be trusted.</summary>
    public HostKey? Unknown { get; init; }
}

/// <summary>What is needed to write a connection.</summary>
public sealed record ProfileRequest
{
    /// <summary>What is known of it, or null.</summary>
    public Profile? Profile { get; init; }
    public bool IsNew { get; init; }
    public string Password { get; init; } = "";
    /// <summary>The secrets that are saved in this computer. They are not shown.</summary>
    public IReadOnlyCollection<string> Saved { get; init; } = [];
    public bool CanSave { get; init; }
    public required Func<Profile, IReadOnlyDictionary<string, string>, CancellationToken, Task<ConnectionCheck>> Check { get; init; }
    public required Func<HostKey, Task> Trust { get; init; }
}

/// <param name="Secrets">Only the ones that were written.</param>
/// <param name="Save">Whether they are kept in this computer.</param>
public sealed record ProfileAnswer(Profile Profile, IReadOnlyDictionary<string, string> Secrets, bool Save, bool Connect);
