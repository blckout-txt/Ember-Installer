using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>"Restore last good backup": puts the game back the way the newest verified backup recorded it.</summary>
public static class Recovery
{
    public sealed record Plan(BackupRecord Backup, IReadOnlyList<string>? PatchedApks, string Description);

    /// <summary>What a restore would do, or null when there is no verified backup.</summary>
    public static async Task<Plan?> PlanAsync()
    {
        var backup = BackupRetention.LastGood(await BackupService.ListAsync());
        if (backup == null) return null;

        // A modded backup needs the patched build that matches it; the cache has it when nothing was cleared
        IReadOnlyList<string>? apks = null;
        if (backup.Kind != BackupKind.Vanilla && ModInstaller.Current?.LimeLoaderVersion is { Length: > 0 } lime)
            apks = Patching.Cached(backup.GameVersionCode, lime);

        var what = string.Join(", ", backup.Parts.Where(p => !p.Absent).Select(p => p.Name));
        return new Plan(backup, apks, $"{backup.Id} ({backup.Kind}, versionCode {backup.GameVersionCode}): {what}");
    }

    public static async Task RestoreAsync(Plan plan, Action<string> progress, CancellationToken token)
    {
        if (!await Adb.EnsureConnectedAsync()) throw new InvalidOperationException("The headset is not connected");
        var installed = await DeviceGame.GetInstalledAsync();
        if (installed == null || installed.VersionCode != plan.Backup.GameVersionCode)
        {
            if (plan.PatchedApks == null)
                throw new InvalidOperationException(
                    $"The game ({(installed == null ? "not installed" : $"versionCode {installed.VersionCode}")}) does not match the backup (versionCode {plan.Backup.GameVersionCode}), " +
                    "and there is no cached build to install. Install the game from the Meta store, then restore again.");
            progress("Installing the patched build from the cache...");
            if (installed != null) await Adb.UninstallAsync(Game.Config.PackageName);
            await Adb.InstallAsync(plan.PatchedApks);
            await DeviceGame.GrantStorageAsync();
        }

        await BackupService.RestoreAsync(plan.Backup, plan.Backup.Parts.Select(p => p.Name).ToList(), progress, token);
        AppLog.Write($"Restored backup {plan.Backup.Id}");
    }
}
