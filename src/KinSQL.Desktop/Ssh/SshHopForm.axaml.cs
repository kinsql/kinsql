using Avalonia.Controls;
using Avalonia.Interactivity;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Localization;

namespace KinSQL.Desktop.Ssh;

public sealed partial class SshHopForm : UserControl
{
    public SshHopForm()
    {
        DataContext = Texts.Current;
        InitializeComponent();
        Show(new SshHop());
    }

    public void Show(SshHop hop)
    {
        HostBox.Text = hop.Host;
        PortBox.Text = hop.Port.ToString();
        UserBox.Text = hop.User;
        LoginBox.SelectedIndex = (int)hop.Login;
        KeyBox.Text = hop.KeyFile;
    }

    /// <returns>What is missing, or null.</returns>
    public string? Problem()
    {
        var isComplete = !string.IsNullOrWhiteSpace(HostBox.Text) && !string.IsNullOrWhiteSpace(UserBox.Text)
            && int.TryParse(PortBox.Text, out var port) && port is > 0 and <= 65535;
        if (!isComplete) return Texts.Current.SshIncomplete;
        if (LoginBox.SelectedIndex != (int)SshLogin.Key) return null;
        return string.IsNullOrWhiteSpace(KeyBox.Text) ? Texts.Current.SshIncomplete : File.Exists(KeyBox.Text.Trim()) ? null : Texts.Current.FileMissing(KeyBox.Text.Trim());
    }

    public SshHop ToHop() => new()
    {
        Host = HostBox.Text!.Trim(),
        Port = int.Parse(PortBox.Text!),
        User = UserBox.Text!.Trim(),
        Login = (SshLogin)LoginBox.SelectedIndex,
        KeyFile = LoginBox.SelectedIndex == (int)SshLogin.Key ? KeyBox.Text!.Trim() : "",
    };

    private void OnLoginChanged(object? sender, SelectionChangedEventArgs e) => KeyFields.IsVisible = LoginBox.SelectedIndex == (int)SshLogin.Key;

    private async void OnBrowse(object? sender, RoutedEventArgs e) => await ConnectionForm.BrowseAsync(this, KeyBox, Texts.Current.SshKey);
}
