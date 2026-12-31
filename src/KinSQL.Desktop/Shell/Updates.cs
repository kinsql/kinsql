using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using KinSQL.Desktop.Storage;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace KinSQL.Desktop.Shell;

public enum UpdateState { Nothing, Looking, IsLast, Found, Downloading, Ready, Failed }

/// <summary>
/// Looks for a later version. It only connects if the user asks for it, or turned on in the preferences that it looks
/// once a day.
/// </summary>
/// <param name="manager">What knows the versions, if it is not GitHub.</param>
public sealed partial class Updates(Settings settings, Func<UpdateManager>? manager = null) : ObservableObject
{
    public const string Repository = "https://github.com/kinsql/kinsql";

    // Only the program that was started knows how it was installed.
    private static readonly bool IsKnown = VelopackLocator.IsCurrentSet;

    private UpdateManager? _manager;
    private UpdateInfo? _found;

    /// <summary>The whole version, and after a plus sign the commit that it was built from.</summary>
    public static string Build { get; } = typeof(Updates).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
    public static string Version { get; } = Build.Split('+')[0];

    /// <summary>It has something after the number, like 0.1.0-alpha.1.</summary>
    public static bool IsPreview { get; } = Version.Contains('-');

    /// <summary>If not, it was copied or built by hand, and it is updated in the same way.</summary>
    public bool IsInstalled { get; } = manager?.Invoke().IsInstalled ?? (IsKnown && new UpdateManager(new GithubSource(Repository, null, false)).IsInstalled);

    [ObservableProperty] public partial UpdateState State { get; private set; }
    [ObservableProperty] public partial string Found { get; private set; } = "";
    [ObservableProperty] public partial int Percent { get; private set; }
    [ObservableProperty] public partial string Problem { get; private set; } = "";

    public async Task FindAsync()
    {
        if (!IsInstalled || State is UpdateState.Looking or UpdateState.Downloading or UpdateState.Ready) return;
        State = UpdateState.Looking;
        try
        {
            _manager = manager?.Invoke() ?? new(new GithubSource(Repository, null, settings.UsesPreviews));
            _found = await _manager.CheckForUpdatesAsync();
            settings.LastCheck = DateTimeOffset.Now;
            Found = _found?.TargetFullRelease.Version.ToString() ?? "";
            State = _found == null ? UpdateState.IsLast : UpdateState.Found;
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    public async Task DownloadAsync()
    {
        if (State != UpdateState.Found || _manager is not { } source || _found is not { } found) return;
        (State, Percent) = (UpdateState.Downloading, 0);
        try
        {
            await source.DownloadUpdatesAsync(found, percent => Avalonia.Threading.Dispatcher.UIThread.Post(() => Percent = percent));
            State = UpdateState.Ready;
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    private void Fail(Exception error) => (Problem, State) = (Errors.Describe(error), UpdateState.Failed);

    /// <summary>Once a day, if the user wants it.</summary>
    public async Task FindNowAndThenAsync()
    {
        if (!settings.ChecksUpdates || DateTimeOffset.Now - settings.LastCheck < TimeSpan.FromDays(1)) return;
        await FindAsync();
        if (settings.DownloadsUpdates) await DownloadAsync();
    }

    /// <summary>Another process waits until the application is closed, changes it and opens it again.</summary>
    public void ApplyAfterClosing() => _manager!.WaitExitThenApplyUpdates(_found!.TargetFullRelease, silent: false, restart: true);
}
