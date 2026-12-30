using Avalonia;
using Velopack;

namespace KinSQL.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // What the installer asks for when it installs, updates or removes. An update is never applied without asking.
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}
