using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Ssh;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Connections;

public enum ConnectionState { Disconnected, Connecting, Connected }

/// <summary>A saved connection, and what is open in it.</summary>
public sealed partial class Connection(Profile profile) : ViewModel
{
    private const string Password = "password";

    private SqlSession? _session;
    private SshTunnel? _tunnel;
    // Only while it is connected, to open the sessions of the tabs.
    private string _password = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Provider))]
    public partial Profile Profile { get; set; } = profile;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected))]
    public partial ConnectionState State { get; private set; }

    /// <summary>Whether its tabs can change data. It is turned on by the user, and it is always visible.</summary>
    [ObservableProperty] public partial bool CanWrite { get; set; } = StartsWriting(profile);

    partial void OnProfileChanged(Profile value) => CanWrite = StartsWriting(value);

    private static bool StartsWriting(Profile profile) => profile.Environment == DatabaseEnvironment.Development && profile.Options.CanWrite;

    public bool IsConnected => State == ConnectionState.Connected;
    public string Name => Profile.Name;
    public DatabaseProvider Provider => Providers.Find(Profile.Provider);
    public string ServerVersion => _session?.ServerVersion ?? "";
    public bool IsEncrypted => _session?.IsEncrypted ?? false;

    /// <summary>Only while it is connected.</summary>
    public Catalog? Catalog { get; private set; }

    /// <summary>The passwords that are needed to connect.</summary>
    public IReadOnlyList<NeededSecret> NeededSecrets()
    {
        var needed = new List<NeededSecret>();
        for (var i = 0; i < Profile.Options.Hops.Count; i++)
        {
            var hop = Profile.Options.Hops[i];
            if (hop.Login == SshLogin.Password) needed.Add(new($"ssh{i}", T.PasswordOf(hop.ToString())));
            else if (hop.Login == SshLogin.Key && SshTunnel.NeedsPassphrase(hop.KeyFile)) needed.Add(new($"ssh{i}", T.PassphraseOf(Path.GetFileName(hop.KeyFile))));
        }
        if (!Provider.IsFile) needed.Add(new(Password, T.PasswordOf($"{Profile.User}@{Profile.Host}:{Profile.Port}")));
        return needed;
    }

    public async Task ConnectAsync(IReadOnlyDictionary<string, string> secrets, HostKeys hosts, CancellationToken cancel = default)
    {
        if (State != ConnectionState.Disconnected) return;
        State = ConnectionState.Connecting;
        try
        {
            _password = secrets.GetValueOrDefault(Password, "");
            var hops = Profile.Options.Hops;
            if (hops.Count > 0) _tunnel = new SshTunnel(hops, [.. hops.Select((_, i) => secrets.GetValueOrDefault($"ssh{i}", ""))], hosts, Profile.Host, Profile.Port);
            // The one of the explorer never writes.
            _session = await OpenSessionAsync("", false, cancel);
            Catalog = new Catalog(_session);
            State = ConnectionState.Connected;
        }
        catch
        {
            await ForgetAsync();
            throw;
        }
    }

    /// <summary>A connection to the server of its own, for a tab.</summary>
    public Task<SqlSession> OpenSessionAsync(string schema, CancellationToken cancel = default) => OpenSessionAsync(schema, CanWrite, cancel);

    private async Task<SqlSession> OpenSessionAsync(string schema, bool canWrite, CancellationToken cancel)
    {
        var tunnel = _tunnel;
        if (tunnel != null) await tunnel.EnsureAsync(cancel);
        var settings = new ConnectionSettings
        {
            Host = tunnel?.LocalHost ?? Profile.Host,
            Port = tunnel?.LocalPort ?? Profile.Port,
            // The certificate has the name of the server, not the one of the tunnel.
            ServerName = Profile.Host,
            User = Profile.User,
            Password = _password,
            Database = Profile.Database,
            Schema = schema,
            CanWrite = canWrite,
            Encryption = Profile.Encryption,
            AuthorityFile = Profile.Options.AuthorityFile,
            CertificateFile = Profile.Options.CertificateFile,
            KeyFile = Profile.Options.KeyFile,
            BeforeOpen = tunnel == null ? null : tunnel.EnsureAsync,
        };
        return await Task.Run(() => Provider.OpenAsync(settings, cancel), cancel);
    }

    private async Task ForgetAsync()
    {
        _password = "";
        Catalog = null;
        var (session, tunnel) = (_session, _tunnel);
        (_session, _tunnel) = (null, null);
        State = ConnectionState.Disconnected;
        if (session != null) await Task.Run(async () => await session.DisposeAsync());
        if (tunnel != null) await tunnel.DisposeAsync();
    }

    public Task DisconnectAsync() => State == ConnectionState.Connected ? ForgetAsync() : Task.CompletedTask;
}

/// <param name="Name">What it is, inside the connection.</param>
/// <param name="Label">How it is asked for.</param>
public sealed record NeededSecret(string Name, string Label);
