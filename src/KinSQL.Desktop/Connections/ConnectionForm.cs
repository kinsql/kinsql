using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Design;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Ssh;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Connections;

/// <summary>The data of a connection, in three parts: the server, the encryption and the SSH tunnel.</summary>
internal sealed class ConnectionForm : UserControl
{
    private static readonly Texts T = Texts.Current;

    private readonly Profile _profile;
    private readonly ProfileRequest _request;
    private readonly List<Control> _parts = [];
    private readonly ContentControl _note = new();

    private readonly ComboBox _provider;
    private readonly TextBox _name = new() { Name = "NameBox" };
    private readonly TextBox _host = new TextBox { Name = "HostBox" }.With("mono");
    private readonly TextBox _port = new TextBox { Name = "PortBox" }.With("mono");
    private readonly TextBox _database = new TextBox { Name = "DatabaseBox" }.With("mono");
    private readonly TextBox _file = new TextBox { Name = "FileBox" }.With("mono");
    private readonly TextBox _user = new TextBox { Name = "UserBox" }.With("mono");
    private readonly TextBox _password = Secret("PasswordBox");
    private readonly ComboBox _environment;
    private readonly CheckBox _save;
    private readonly Control _serverFields;
    private readonly Control _fileFields;

    private readonly ComboBox _encryption;
    private readonly TextBlock _encryptionHelp = Ui.Text("", "small muted");
    private readonly TextBox _authority = File("AuthorityBox", T.AuthorityFile, IconKind.ShieldCheck);
    private readonly TextBox _certificate = File("CertificateBox", T.CertificateFile);
    private readonly TextBox _certificateKey = File("CertificateKeyBox", T.CertificateKeyFile);

    private readonly ToggleSwitch _usesSsh;
    private readonly HopFields _ssh = new("Ssh");
    private readonly CheckBox _usesJump;
    private readonly HopFields _jump = new("Jump");

    private string _defaultPort = "";

    public ConnectionForm(Profile profile) : this(new ProfileRequest { Profile = profile, Check = (_, _, _) => Task.FromResult(new ConnectionCheck()), Trust = _ => Task.CompletedTask }) { }

    public ConnectionForm(ProfileRequest request)
    {
        _request = request;
        _profile = request.Profile ?? new Profile { Provider = Providers.All[0].Id, Host = "localhost" };
        var options = _profile.Options;

        _provider = new ComboBox { Name = "ProviderBox", ItemsSource = Providers.All, SelectedItem = Providers.Find(_profile.Provider), ItemTemplate = Ui.Template<DatabaseProvider>(provider => Ui.Row(8, Ui.Icon(IconKind.Database), Ui.Line(provider.Name))) };
        (_name.Text, _host.Text, _user.Text, _password.Text) = (_profile.Name, _profile.Host, _profile.User, request.Password);
        _database.Text = _file.Text = _profile.Database;
        if (_profile.Port > 0) _port.Text = _profile.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _environment = Ui.Choice([T.Development, T.Staging, T.Production], (int)_profile.Environment);
        _environment.Name = "EnvironmentBox";
        _save = Ui.Check(T.SavePassword, request.Saved.Count > 0);
        (_save.Name, _save.IsVisible) = ("SaveBox", request.CanSave);
        _file.InnerRightContent = Browse(_file, T.DatabaseFile);

        _serverFields = Ui.Column(15,
            Line((Ui.Field(T.Host, _host), 9), (Ui.Field(T.Port, _port), 3)),
            Line((Ui.Field(T.Database, _database), 7), (Ui.Field(T.Environment, _environment), 5)),
            Line((Ui.Field(T.User, _user), 6), (Ui.Field(T.Password, _password), 6)),
            request.CanSave ? _save : Ui.Text(T.NoStore, "small muted"));
        _fileFields = Ui.Field(T.DatabaseFile, _file, T.DatabaseFileHelp);
        _parts.Add(Ui.Column(15, Line((Ui.Field(T.Engine, _provider), 4), (Ui.Field(T.ConnectionName, _name), 8)), _serverFields, _fileFields));

        _encryption = Ui.Choice([T.EncryptionVerified, T.EncryptionAuthority, T.EncryptionRequired, T.EncryptionPreferred], (int)_profile.Encryption, ShowEncryption);
        _encryption.Name = "EncryptionBox";
        (_authority.Text, _certificate.Text, _certificateKey.Text) = (options.AuthorityFile, options.CertificateFile, options.KeyFile);
        _authority.PlaceholderText = T.AuthorityOfSystem;
        _certificate.PlaceholderText = _certificateKey.PlaceholderText = T.Optional;
        var mode = Ui.Field(T.EncryptionLabel, _encryption);
        mode.Children.Add(_encryptionHelp);
        _parts.Add(Ui.Column(15, mode, Ui.Field(T.AuthorityFile, _authority),
            Line((Ui.Field(T.CertificateFile, _certificate), 6), (Ui.Field(T.CertificateKeyFile, _certificateKey), 6)),
            Ui.Note("info", IconKind.Info, T.EncryptionModes, T.EncryptionModesText)));
        ShowEncryption(_encryption.SelectedIndex);

        var hops = options.Hops;
        if (hops.Count > 0) _ssh.Show(hops[^1]);
        if (hops.Count > 1) _jump.Show(hops[0]);
        _usesSsh = Ui.Switch(hops.Count > 0, _ => ShowHops()).Named(T.UseSsh);
        _usesSsh.Name = "SshBox";
        _usesJump = Ui.Check(T.UseJump, hops.Count > 1, _ => ShowHops());
        _usesJump.Name = "JumpBox";
        _parts.Add(Ui.Column(15, Ui.Spread(Ui.Column(0, Ui.Text(T.UseSsh, "bold"), Ui.Text(T.UseSshText, "ink2")), _usesSsh), _ssh, _usesJump, _jump));
        ShowHops();

        var parts = new Panel();
        parts.Children.AddRange(_parts);
        Content = new StackPanel { Spacing = 15, MinHeight = 395, Children = { parts, _note } };
        Tabs = Ui.Tabs(T.Connection, [T.General, "SSL", T.SshTunnel], 0, ShowPart);
        ShowPart(0);
        _provider.SelectionChanged += (_, _) => ShowProvider();
        ShowProvider();
        // A saved password is only for the server that it was saved for.
        foreach (var box in new[] { _host, _port, _user }) box.TextChanged += (_, _) => ShowSaved();
        ShowSaved();
        AttachedToVisualTree += (_, _) => (_name.Text is null or "" ? _name : _password.IsEffectivelyVisible && _password.Text is null or "" ? _password : _name).Focus();
    }

    /// <summary>To choose the part that is seen.</summary>
    public ListBox Tabs { get; }

    private DatabaseProvider Provider => (DatabaseProvider)_provider.SelectedItem!;
    private bool UsesSsh => _usesSsh.IsChecked == true && !Provider.IsFile;
    private bool UsesJump => UsesSsh && _usesJump.IsChecked == true;
    public bool Saves => _save.IsChecked == true;

    private void ShowPart(int part)
    {
        for (var i = 0; i < _parts.Count; i++) _parts[i].IsVisible = i == part;
    }

    private void ShowProvider()
    {
        _serverFields.IsVisible = Tabs.IsVisible = !Provider.IsFile;
        _fileFields.IsVisible = Provider.IsFile;
        if (Provider.IsFile) Tabs.SelectedIndex = 0;
        // A port that was written is kept.
        var port = Provider.DefaultPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (_port.Text is null or "" || _port.Text == _defaultPort) _port.Text = port;
        _defaultPort = port;
        ShowSaved();
    }

    private void ShowEncryption(int mode) => _encryptionHelp.Text = T.EncryptionHelp((Encryption)mode);

    private void ShowHops()
    {
        _ssh.IsVisible = _usesJump.IsVisible = _usesSsh.IsChecked == true;
        _jump.IsVisible = _ssh.IsVisible && _usesJump.IsChecked == true;
        ShowSaved();
    }

    private void ShowSaved()
    {
        var isSame = Provider.Id == _profile.Provider && Written(_host) == _profile.Host && Written(_port) == _profile.Port.ToString(System.Globalization.CultureInfo.InvariantCulture) && _user.Text == _profile.User;
        _password.PlaceholderText = isSame && _request.Saved.Contains("password") ? T.SavedSecret : "";
        _jump.ShowSaved(_request.Saved.Contains("ssh0"));
        _ssh.ShowSaved(_request.Saved.Contains(_usesJump.IsChecked == true ? "ssh1" : "ssh0"));
    }

    /// <returns>What is missing, or null.</returns>
    public string? Problem()
    {
        var (part, problem) = Find();
        if (problem != null && Tabs.IsVisible) Tabs.SelectedIndex = part;
        return problem;
    }

    private (int Part, string? Problem) Find()
    {
        if (string.IsNullOrWhiteSpace(_name.Text)) return (0, T.NameNeeded);
        if (Provider.IsFile) return (0, Written(_file).Length == 0 ? T.DatabaseNeeded : null);
        if (Written(_host).Length == 0) return (0, T.HostNeeded);
        if (!(int.TryParse(_port.Text, out var port) && port is > 0 and <= 65535)) return (0, T.InvalidPort);
        if (Written(_certificate).Length > 0 != Written(_certificateKey).Length > 0) return (1, T.CertificateIncomplete);
        if (new[] { _authority, _certificate, _certificateKey }.Select(Written).FirstOrDefault(file => file.Length > 0 && !System.IO.File.Exists(file)) is { } missing) return (1, T.FileMissing(missing));
        if (UsesSsh && _ssh.Problem() is { } ssh) return (2, ssh);
        if (UsesJump && _jump.Problem() is { } jump) return (2, jump);
        return (0, null);
    }

    // The mode and its confirmations are not in this form.
    private ProfileOptions Options() => new ProfileOptions { CanWrite = _profile.Options.CanWrite, ConfirmsWrites = _profile.Options.ConfirmsWrites } is var kept && Provider.IsFile ? kept : kept with
    {
        Hops = !UsesSsh ? [] : UsesJump ? [_jump.ToHop(), _ssh.ToHop()] : [_ssh.ToHop()],
        AuthorityFile = Written(_authority),
        CertificateFile = Written(_certificate),
        KeyFile = Written(_certificateKey),
    };

    public Profile ToProfile() => _profile with
    {
        Name = _name.Text!.Trim(),
        Provider = Provider.Id,
        Host = Provider.IsFile ? "" : Written(_host),
        Port = Provider.IsFile ? 0 : int.Parse(_port.Text!, System.Globalization.CultureInfo.InvariantCulture),
        User = Provider.IsFile ? "" : _user.Text ?? "",
        Database = Written(Provider.IsFile ? _file : _database),
        Encryption = (Encryption)_encryption.SelectedIndex,
        Environment = (DatabaseEnvironment)_environment.SelectedIndex,
        Options = Options(),
    };

    /// <summary>Only what was written now.</summary>
    public IReadOnlyDictionary<string, string> Secrets()
    {
        var secrets = new Dictionary<string, string>();
        if (Provider.IsFile) return secrets;
        Add("password", _password.Text);
        if (UsesJump) Add("ssh0", _jump.Secret);
        if (UsesSsh) Add(UsesJump ? "ssh1" : "ssh0", _ssh.Secret);
        return secrets;

        void Add(string name, string? value)
        {
            if (value is { Length: > 0 }) secrets[name] = value;
        }
    }

    /// <summary>Connects to see if it works, and says how it went.</summary>
    public async Task<bool> TryAsync(CancellationToken cancel)
    {
        Mark(ProblemPlace.None);
        if (Problem() is { } missing)
        {
            _note.Content = Ui.Note("bad", IconKind.CircleAlert, missing);
            return false;
        }
        _note.Content = Ui.Note("info", IconKind.LoaderCircle, T.Connecting);
        var check = await _request.Check(ToProfile(), Secrets(), cancel);
        if (cancel.IsCancellationRequested) return false;
        if (check.Unknown is { } key)
        {
            Tabs.SelectedIndex = 2;
            var trust = Ui.Button(T.Trust, () => _ = TrustAsync(key, cancel), name: "TrustButton");
            _note.Content = Ui.Note("warn", IconKind.ShieldCheck, T.FirstTimeOf($"{key.Host}:{key.Port}"), $"{key.Type}\n{key.Fingerprint}\n{T.CompareFingerprint}", trust);
            return false;
        }
        if (check.Problem is { } problem)
        {
            Mark(problem.Place);
            var copy = Ui.Button(T.Copy, () => Copy(problem), IconKind.Copy, "ghost");
            var note = Ui.Note("bad", IconKind.CircleAlert, problem.Title, "", copy);
            var words = (StackPanel)((Grid)note.Child!).Children[1];
            words.Children.Add(new SelectableTextBlock { Text = problem.Answer, TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 11 }.With("mono"));
            if (problem.Advice.Length > 0) words.Children.Add(Ui.Text(problem.Advice).Paint(TextBlock.ForegroundProperty, "Ink"));
            _note.Content = note;
            return false;
        }
        _note.Content = Ui.Note("ok", IconKind.Check, $"{T.ItConnects} · {check.Version}{(Provider.IsFile ? "" : $" · {(check.IsEncrypted ? T.Encrypted : T.NotEncrypted)}")}");
        return true;
    }

    private async Task TrustAsync(HostKey key, CancellationToken cancel)
    {
        await _request.Trust(key);
        await TryAsync(cancel);
    }

    private async void Copy(ConnectionProblem problem)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try { await clipboard.SetTextAsync($"{problem.Title}\n{problem.Answer}"); }
        catch (Exception) { /* Another program has the clipboard open. */ }
    }

    /// <summary>Goes to what has to be corrected.</summary>
    private void Mark(ProblemPlace place)
    {
        _host.Classes.Set("wrong", place == ProblemPlace.Server);
        _password.Classes.Set("wrong", place == ProblemPlace.Login);
        _database.Classes.Set("wrong", place == ProblemPlace.Database);
        if (place != ProblemPlace.None && Tabs.IsVisible) Tabs.SelectedIndex = place switch { ProblemPlace.Certificates => 1, ProblemPlace.Tunnel => 2, _ => 0 };
    }

    // Pieces

    private static string Written(TextBox box) => box.Text?.Trim() ?? "";

    /// <summary>Fields side by side. All the widths together are twelve.</summary>
    internal static Grid Line(params ReadOnlySpan<(Control Field, int Width)> fields)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        for (var i = 0; i < 12; i++) grid.ColumnDefinitions.Add(new(1, GridUnitType.Star));
        var at = 0;
        foreach (var (field, width) in fields)
        {
            Grid.SetColumnSpan(field.At(at), width);
            grid.Children.Add(field);
            at += width;
        }
        return grid;
    }

    /// <summary>What is written is not seen, unless it is asked for.</summary>
    internal static TextBox Secret(string name)
    {
        var box = new TextBox { Name = name, PasswordChar = '●' }.With("mono");
        var eye = Ui.Button(T.ShowPassword, () => box.RevealPassword = !box.RevealPassword, IconKind.Eye, "ghost small");
        eye.Margin = new(0, 0, 4, 0);
        box.InnerRightContent = eye;
        return box;
    }

    internal static TextBox File(string name, string title, IconKind icon = IconKind.None)
    {
        var box = new TextBox { Name = name }.With("mono");
        if (icon != IconKind.None) box.InnerLeftContent = Ui.InnerIcon(icon);
        box.InnerRightContent = Browse(box, title);
        return box;
    }

    private static Button Browse(TextBox box, string title)
    {
        var button = Ui.Button(T.Browse, () => _ = BrowseAsync(box, title), IconKind.FolderOpen, "ghost small");
        button.Margin = new(0, 0, 4, 0);
        return button;
    }

    private static async Task BrowseAsync(TextBox box, string title)
    {
        if (TopLevel.GetTopLevel(box) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title });
        if (files is [var file] && file.TryGetLocalPath() is { } path) box.Text = path;
    }
}

/// <summary>The data of an SSH server.</summary>
internal sealed class HopFields : StackPanel
{
    private static readonly Texts T = Texts.Current;

    private readonly TextBox _host;
    private readonly TextBox _port;
    private readonly TextBox _user;
    private readonly TextBox _key;
    private readonly TextBox _secret;
    private readonly Control _keyField;
    private readonly StackPanel _secretField;
    private readonly ListBox _login;
    private bool _isSaved;
    private SshHop _shown = new();

    /// <param name="name">What its controls are called.</param>
    public HopFields(string name)
    {
        Spacing = 15;
        _host = new TextBox { Name = $"{name}HostBox" }.With("mono");
        _port = new TextBox { Name = $"{name}PortBox" }.With("mono");
        _user = new TextBox { Name = $"{name}UserBox" }.With("mono");
        _key = ConnectionForm.File($"{name}KeyBox", T.SshKey, IconKind.Key);
        _secret = ConnectionForm.Secret($"{name}SecretBox");
        var login = Ui.Segmented(T.SshLoginLabel, [T.SshKey, T.SshAgent, T.Password], 0, ShowLogin);
        login.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        _login = (ListBox)login.Child!;
        _keyField = Ui.Field(T.SshKeyFile, _key);
        _secretField = Ui.Field(T.Passphrase, _secret);
        Children.AddRange([
            ConnectionForm.Line((Ui.Field(T.SshHost, _host), 9), (Ui.Field(T.Port, _port), 3)),
            ConnectionForm.Line((Ui.Field(T.SshUser, _user), 5), (Ui.Field(T.SshLoginLabel, login), 7)),
            _keyField, _secretField]);
        foreach (var box in new[] { _host, _port, _user, _key }) box.TextChanged += (_, _) => ShowSecret();
        Show(new SshHop());
    }

    public string? Secret => _login.SelectedIndex == (int)SshLogin.Agent ? null : _secret.Text;

    public void Show(SshHop hop)
    {
        _shown = hop;
        (_host.Text, _port.Text, _user.Text, _key.Text) = (hop.Host, hop.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), hop.User, hop.KeyFile);
        _login.SelectedIndex = (int)hop.Login;
        ShowLogin(_login.SelectedIndex);
    }

    public void ShowSaved(bool isSaved)
    {
        _isSaved = isSaved;
        ShowSecret();
    }

    private void ShowLogin(int login)
    {
        _keyField.IsVisible = login == (int)SshLogin.Key;
        _secretField.IsVisible = login != (int)SshLogin.Agent;
        ((TextBlock)_secretField.Children[0]).Text = login == (int)SshLogin.Key ? T.Passphrase : T.Password;
        _secret.Named(login == (int)SshLogin.Key ? T.Passphrase : T.Password);
        ShowSecret();
    }

    private void ShowSecret() => _secret.PlaceholderText = _isSaved && Problem() == null && ToHop() == _shown ? T.SavedSecret : _login.SelectedIndex == (int)SshLogin.Key ? T.OnlyIfItHasOne : "";

    /// <returns>What is missing, or null.</returns>
    public string? Problem()
    {
        var isComplete = !string.IsNullOrWhiteSpace(_host.Text) && !string.IsNullOrWhiteSpace(_user.Text) && int.TryParse(_port.Text, out var port) && port is > 0 and <= 65535;
        if (!isComplete) return T.SshIncomplete;
        if (_login.SelectedIndex != (int)SshLogin.Key) return null;
        return string.IsNullOrWhiteSpace(_key.Text) ? T.SshIncomplete : File.Exists(_key.Text.Trim()) ? null : T.FileMissing(_key.Text.Trim());
    }

    public SshHop ToHop() => new()
    {
        Host = _host.Text!.Trim(),
        Port = int.Parse(_port.Text!, System.Globalization.CultureInfo.InvariantCulture),
        User = _user.Text!.Trim(),
        Login = (SshLogin)_login.SelectedIndex,
        KeyFile = _login.SelectedIndex == (int)SshLogin.Key ? _key.Text!.Trim() : "",
    };
}
