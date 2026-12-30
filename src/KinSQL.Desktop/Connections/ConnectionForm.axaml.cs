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
        AttachedToVisualTree += (_, _) => NameBox.Focus();
    }

    private DatabaseProvider Provider => (DatabaseProvider)ProviderBox.SelectedItem!;

    /// <returns>What is missing, or null.</returns>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text)) return Texts.Current.NameNeeded;
        if (Provider.IsFile) return string.IsNullOrWhiteSpace(FileBox.Text) ? Texts.Current.DatabaseNeeded : null;
        if (string.IsNullOrWhiteSpace(HostBox.Text)) return Texts.Current.HostNeeded;
        return int.TryParse(PortBox.Text, out var port) && port is > 0 and <= 65535 ? null : Texts.Current.InvalidPort;
    }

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
    };

    private void OnProviderChanged(object? sender, SelectionChangedEventArgs e)
    {
        ServerFields.IsVisible = PasswordNote.IsVisible = !Provider.IsFile;
        FileFields.IsVisible = Provider.IsFile;
        // A port that was written is kept.
        if (PortBox.Text is null or "" || PortBox.Text == _defaultPort) PortBox.Text = Provider.DefaultPort.ToString();
        _defaultPort = Provider.DefaultPort.ToString();
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = Texts.Current.DatabaseFile });
        if (files is [var file] && file.TryGetLocalPath() is { } path) FileBox.Text = path;
    }
}
