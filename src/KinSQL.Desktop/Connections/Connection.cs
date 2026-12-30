using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Connections;

public enum ConnectionState { Disconnected, Connecting, Connected }

/// <summary>A saved connection, and what is open in it.</summary>
public sealed partial class Connection(Profile profile) : ViewModel
{
    private SqlSession? _session;
    // Only while it is connected, to open the sessions of the tabs.
    private string _password = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Provider))]
    public partial Profile Profile { get; set; } = profile;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected))]
    public partial ConnectionState State { get; private set; }

    public bool IsConnected => State == ConnectionState.Connected;
    public string Name => Profile.Name;
    public DatabaseProvider Provider => Providers.Find(Profile.Provider);
    public string ServerVersion => _session?.ServerVersion ?? "";
    public bool IsEncrypted => _session?.IsEncrypted ?? false;

    /// <summary>Only while it is connected.</summary>
    public Catalog? Catalog { get; private set; }

    public bool NeedsPassword => !Provider.IsFile;

    public async Task ConnectAsync(string password, CancellationToken cancel = default)
    {
        if (State != ConnectionState.Disconnected) return;
        State = ConnectionState.Connecting;
        try
        {
            _password = password;
            _session = await OpenSessionAsync("", cancel);
            Catalog = new Catalog(_session);
            State = ConnectionState.Connected;
        }
        catch
        {
            _password = "";
            State = ConnectionState.Disconnected;
            throw;
        }
    }

    /// <summary>A connection to the server of its own, for a tab.</summary>
    public Task<SqlSession> OpenSessionAsync(string schema, CancellationToken cancel = default)
    {
        var settings = new ConnectionSettings
        {
            Host = Profile.Host,
            Port = Profile.Port,
            User = Profile.User,
            Password = _password,
            Database = Profile.Database,
            Schema = schema,
            Encryption = Profile.Encryption,
        };
        return Task.Run(() => Provider.OpenAsync(settings, cancel), cancel);
    }

    public async Task DisconnectAsync()
    {
        if (_session is not { } session) return;
        _session = null;
        _password = "";
        Catalog = null;
        State = ConnectionState.Disconnected;
        await Task.Run(async () => await session.DisposeAsync());
    }
}
