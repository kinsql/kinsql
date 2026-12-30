using Avalonia;
using Avalonia.Headless;

namespace KinSQL.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Desktop.App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    /// <summary>The thread of the interface, for all the tests.</summary>
    public static HeadlessUnitTestSession Ui { get; } = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
}
