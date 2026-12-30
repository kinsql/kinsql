using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        // The texts are chosen when the first one is needed, so the language has to be known before.
        Settings.Current = LocalData.ReadSettings(LocalData.DefaultFolder);
        desktop.MainWindow = new MainWindow(LocalData.DefaultFolder, desktop.Args ?? []);
        base.OnFrameworkInitializationCompleted();
    }
}
