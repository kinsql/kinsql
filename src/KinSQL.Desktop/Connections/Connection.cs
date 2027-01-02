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
    private CancellationTokenSource? _stop;
    private Task _connecting = Task.CompletedTask;
    // Only while it is connected, to open the sessions of the tabs.
    private string _password = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Provider), nameof(DatabaseName), nameof(Address), nameof(ConfirmsWrites))]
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
    public override string ToString() => Name;

    /// <summary>In production each change is always confirmed.</summary>
    public bool ConfirmsWrites => Profile.Environment == DatabaseEnvironment.Production || Profile.Options.ConfirmsWrites;

    /// <summary>The server stopped answering. It is still open for the user, who has not closed it.</summary>
    [ObservableProperty] public partial bool IsLost { get; set; }

    [ObservableProperty] public partial DateTimeOffset? LastUsed { get; set; } = profile.LastUsed;

    /// <summary>What is being done about it.</summary>
    [ObservableProperty] public partial string Retry { get; set; } = "";

    /// <summary>The name of the database, or the one of its file.</summary>
    public string DatabaseName => Provider.IsFile ? Path.GetFileName(Profile.Database) : Profile.Database.Length > 0 ? Profile.Database : Profile.Name;

    /// <summary>Where it is.</summary>
    public string Address => Provider.IsFile ? Path.GetFileName(Profile.Database) : $"{Profile.Host}:{Profile.Port}";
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

    /// <summary>Whether a secret that was saved for a connection can be sent with another profile. If not, it would go to another server.</summary>
    public static bool IsSameLogin(Profile before, Profile after, string secret)
    {
        var (old, hops) = (before.Options.Hops, after.Options.Hops);
        if (secret == Password)
            return (before.Provider, before.Host, before.Port, before.User) == (after.Provider, after.Host, after.Port, after.User) && old.SequenceEqual(hops);
        return int.TryParse(secret.AsSpan(3), out var i) && i < old.Count && i < hops.Count && old[i] == hops[i];
    }

    public async Task ConnectAsync(IReadOnlyDictionary<string, string> secrets, HostKeys hosts, CancellationToken cancel = default)
    {
        if (State != ConnectionState.Disconnected) return;
        State = ConnectionState.Connecting;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var ended = new TaskCompletionSource();
        (_stop, _connecting) = (stop, ended.Task);
        try
        {
            _password = secrets.GetValueOrDefault(Password, "");
            var hops = Profile.Options.Hops;
            if (hops.Count > 0) _tunnel = new SshTunnel(hops, [.. hops.Select((_, i) => secrets.GetValueOrDefault($"ssh{i}", ""))], hosts, Profile.Host, Profile.Port);
            // The one of the explorer never writes.
            _session = await OpenSessionAsync("", false, stop.Token);
            Catalog = new Catalog(_session);
            State = ConnectionState.Connected;
        }
        catch
        {
            await ForgetAsync();
            throw;
        }
        finally
        {
            _stop = null;
            ended.SetResult();
        }
    }

    /// <summary>A connection to the server of its own, for a tab.</summary>
    public Task<SqlSession> OpenSessionAsync(string schema, CancellationToken cancel = default) => OpenSessionAsync(schema, CanWrite, cancel);

    /// <summary>One that the server keeps without changing anything, whatever the connection allows.</summary>
    public Task<SqlSession> OpenReadingAsync(string schema, CancellationToken cancel) => OpenSessionAsync(schema, false, cancel);

    private async Task<SqlSession> OpenSessionAsync(string schema, bool canWrite, CancellationToken cancel)
    {
        var provider = Provider;
        var settings = await SettingsAsync(schema, canWrite, cancel);
        return await Task.Run(() => provider.OpenAsync(settings, cancel), cancel);
    }

    /// <summary>How to get to the server from here. It has the password, so it is never shown nor kept.</summary>
    public async Task<ConnectionSettings> SettingsAsync(string schema, bool canWrite, CancellationToken cancel)
    {
        // While the tunnel opens, the profile could be changed to another server.
        var (profile, password, tunnel) = (Profile, _password, _tunnel);
        if (tunnel != null) await tunnel.EnsureAsync(cancel);
        return new ConnectionSettings
        {
            Host = tunnel?.LocalHost ?? profile.Host,
            Port = tunnel?.LocalPort ?? profile.Port,
            // The certificate has the name of the server, not the one of the tunnel.
            ServerName = profile.Host,
            User = profile.User,
            Password = password,
            Database = profile.Database,
            Schema = schema,
            CanWrite = canWrite,
            Encryption = profile.Encryption,
            AuthorityFile = profile.Options.AuthorityFile,
            CertificateFile = profile.Options.CertificateFile,
            KeyFile = profile.Options.KeyFile,
            BeforeOpen = tunnel == null ? null : tunnel.EnsureAsync,
        };
    }

    private async Task ForgetAsync()
    {
        _password = "";
        Catalog = null;
        IsLost = false;
        var (session, tunnel) = (_session, _tunnel);
        (_session, _tunnel) = (null, null);
        State = ConnectionState.Disconnected;
        if (session != null) await Task.Run(async () => await session.DisposeAsync());
        if (tunnel != null) await tunnel.DisposeAsync();
    }

    /// <summary>Also stops it if it is still connecting.</summary>
    public async Task DisconnectAsync()
    {
        _stop?.Cancel();
        await _connecting;
        if (State == ConnectionState.Connected) await ForgetAsync();
    }
}

/// <param name="Name">What it is, inside the connection.</param>
/// <param name="Label">How it is asked for.</param>
public sealed record NeededSecret(string Name, string Label);
