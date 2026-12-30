using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace KinSQL.Desktop.Shell;

/// <summary>Looks for a later version. Only when the user asks for it: nothing is sent or downloaded before.</summary>
internal sealed class Updates
{
    public const string Repository = "https://github.com/kinsql/kinsql";

    // Only the program that was started knows how it was installed.
    private readonly UpdateManager? _manager = VelopackLocator.IsCurrentSet ? new(new GithubSource(Repository, null, prerelease: false)) : null;
    private UpdateInfo? _found;

    public static string Version { get; } = typeof(Updates).Assembly.GetName().Version is { } version ? version.ToString(3) : "";

    /// <summary>If not, it was copied or built by hand, and it is updated in the same way.</summary>
    public bool IsInstalled => _manager?.IsInstalled == true;

    /// <returns>The later version, or null.</returns>
    public async Task<string?> FindAsync()
    {
        _found = await _manager!.CheckForUpdatesAsync();
        return _found?.TargetFullRelease.Version.ToString();
    }

    public Task DownloadAsync(Action<int> progress, CancellationToken cancel) => _manager!.DownloadUpdatesAsync(_found!, progress, cancel);

    /// <summary>Another process waits until the application is closed, changes it and opens it again.</summary>
    public void ApplyAfterClosing() => _manager!.WaitExitThenApplyUpdates(_found!.TargetFullRelease, silent: false, restart: true);
}
