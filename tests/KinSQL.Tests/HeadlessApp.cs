using Avalonia;
using Avalonia.Headless;

namespace KinSQL.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Desktop.App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    /// <summary>The tests read what the window says, so it is always the same language.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void ChooseLanguage() => Environment.SetEnvironmentVariable("KINSQL_LANGUAGE", "es");

    /// <summary>The thread of the interface, for all the tests.</summary>
    public static HeadlessUnitTestSession Ui { get; } = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
}
