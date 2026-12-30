using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;

namespace KinSQL.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Desktop.App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    /// <summary>The tests read what the window says, so it is always the same language.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void ChooseLanguage() => Environment.SetEnvironmentVariable("KINSQL_LANGUAGE", "es");

    /// <summary>The key of the shortcuts: Ctrl, or the command key on a Mac.</summary>
    public static RawInputModifiers MainKey { get; } = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    /// <summary>The thread of the interface, for all the tests.</summary>
    public static HeadlessUnitTestSession Ui { get; } = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
}
