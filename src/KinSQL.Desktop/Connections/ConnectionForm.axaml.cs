using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using KinSQL.Core.Connections;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Connections;

/// <summary>The data of a connection.</summary>
public sealed partial class ConnectionForm : UserControl
{
    private readonly Profile _profile;
    private string _defaultPort = "";

    public ConnectionForm() : this(new Profile { Provider = Providers.All[0].Id, Host = "127.0.0.1" }) { }

    public ConnectionForm(Profile profile)
    {
        _profile = profile;
        DataContext = Texts.Current;
        InitializeComponent();
        ProviderBox.ItemsSource = Providers.All;
        NameBox.Text = profile.Name;
        HostBox.Text = profile.Host;
        UserBox.Text = profile.User;
        DatabaseBox.Text = FileBox.Text = profile.Database;
        EncryptionBox.SelectedIndex = (int)profile.Encryption;
        EnvironmentBox.SelectedIndex = (int)profile.Environment;
        ProviderBox.SelectedItem = Providers.Find(profile.Provider);
        if (profile.Port > 0) PortBox.Text = profile.Port.ToString();
        var options = profile.Options;
        if (options.Hops.Count > 0) SshForm.Show(options.Hops[^1]);
        if (options.Hops.Count > 1) JumpForm.Show(options.Hops[0]);
        SshBox.IsChecked = SshPart.IsExpanded = options.Hops.Count > 0;
        JumpBox.IsChecked = options.Hops.Count > 1;
        (AuthorityBox.Text, CertificateBox.Text, CertificateKeyBox.Text) = (options.AuthorityFile, options.CertificateFile, options.KeyFile);
        CertificatesPart.IsExpanded = options.AuthorityFile.Length + options.CertificateFile.Length + options.KeyFile.Length > 0;
        AttachedToVisualTree += (_, _) => NameBox.Focus();
    }

    private DatabaseProvider Provider => (DatabaseProvider)ProviderBox.SelectedItem!;

    /// <returns>What is missing, or null.</returns>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text)) return Texts.Current.NameNeeded;
        if (Provider.IsFile) return string.IsNullOrWhiteSpace(FileBox.Text) ? Texts.Current.DatabaseNeeded : null;
        if (string.IsNullOrWhiteSpace(HostBox.Text)) return Texts.Current.HostNeeded;
        if (!(int.TryParse(PortBox.Text, out var port) && port is > 0 and <= 65535)) return Texts.Current.InvalidPort;
        if (UsesSsh && SshForm.Problem() is { } ssh) return ssh;
        if (UsesSsh && JumpBox.IsChecked == true && JumpForm.Problem() is { } jump) return jump;
        if (Written(CertificateBox).Length > 0 != Written(CertificateKeyBox).Length > 0) return Texts.Current.CertificateIncomplete;
        return new[] { AuthorityBox, CertificateBox, CertificateKeyBox }.Select(Written).FirstOrDefault(file => file.Length > 0 && !File.Exists(file)) is { } missing
            ? Texts.Current.FileMissing(missing) : null;
    }

    private bool UsesSsh => SshBox.IsChecked == true;

    private static string Written(TextBox box) => box.Text?.Trim() ?? "";

    // The mode is not in this form.
    private ProfileOptions Options() => Provider.IsFile ? new() { CanWrite = _profile.Options.CanWrite } : new()
    {
        CanWrite = _profile.Options.CanWrite,
        Hops = !UsesSsh ? [] : JumpBox.IsChecked == true ? [JumpForm.ToHop(), SshForm.ToHop()] : [SshForm.ToHop()],
        AuthorityFile = Written(AuthorityBox),
        CertificateFile = Written(CertificateBox),
        KeyFile = Written(CertificateKeyBox),
    };

    public Profile ToProfile() => _profile with
    {
        Name = NameBox.Text!.Trim(),
        Provider = Provider.Id,
        Host = Provider.IsFile ? "" : HostBox.Text!.Trim(),
        Port = Provider.IsFile ? 0 : int.Parse(PortBox.Text!),
        User = Provider.IsFile ? "" : UserBox.Text ?? "",
        Database = (Provider.IsFile ? FileBox : DatabaseBox).Text?.Trim() ?? "",
        Encryption = (Encryption)EncryptionBox.SelectedIndex,
        Environment = (DatabaseEnvironment)EnvironmentBox.SelectedIndex,
        Options = Options(),
    };

    private void OnProviderChanged(object? sender, SelectionChangedEventArgs e)
    {
        ServerFields.IsVisible = ServerExtras.IsVisible = !Provider.IsFile;
        FileFields.IsVisible = Provider.IsFile;
        // A port that was written is kept.
        if (PortBox.Text is null or "" || PortBox.Text == _defaultPort) PortBox.Text = Provider.DefaultPort.ToString();
        _defaultPort = Provider.DefaultPort.ToString();
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: TextBox box }) await BrowseAsync(this, box, Avalonia.Automation.AutomationProperties.GetName(box) ?? "");
    }

    internal static async Task BrowseAsync(Control control, TextBox box, string title)
    {
        if (TopLevel.GetTopLevel(control) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title });
        if (files is [var file] && file.TryGetLocalPath() is { } path) box.Text = path;
    }
}
