using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>Checks the releases repository for a newer mod or Lime Loader (on launch, when enabled in settings).</summary>
public static class UpdateService
{
    public sealed record Available(UpdateKind Kind, ReleaseService.Release Release);

    public static Available? Last { get; private set; }

    /// <summary>
    /// Compares the latest release with what is installed. A different Lime Loader invalidates the patched-APK
    /// cache at once (those builds are stale). Returns null when there is nothing to report.
    /// </summary>
    public static async Task<Available?> CheckAsync(bool force = false, CancellationToken token = default)
    {
        var lastCheck = Preferences.Default.Get("last_update_check", 0L);
        if (!force && (!Settings.CheckForUpdates || DateTimeOffset.UtcNow.ToUnixTimeSeconds() - lastCheck < 30 * 60)) return Last;
        Preferences.Default.Set("last_update_check", DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        var installed = ModInstaller.Current;
        var baseline = Tasks.Baseline;
        if (installed == null || baseline == null) return Last = null; // setup installs the latest anyway

        var release = await ReleaseService.LatestAsync(token);
        var kind = UpdatePlanner.Plan(installed.ModVersion, installed.LimeLoaderVersion, release.Manifest, baseline.VersionCode, baseline.LibIl2CppSha512);
        if (kind == UpdateKind.LoaderAndMod) Patching.InvalidateExcept(release.Manifest.LimeLoaderVersionText);
        AppLog.Write($"Update check: {kind} (installed {installed.ModVersion} / Lime Loader {installed.LimeLoaderVersion}, latest {release.Manifest.ModVersionText} / {release.Manifest.LimeLoaderVersionText})");
        return Last = kind == UpdateKind.UpToDate ? null : new Available(kind, release);
    }
}
