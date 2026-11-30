using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>Shared pieces of the setup and startup-task flows.</summary>
public static class Tasks
{
    public static readonly ITaskStore Store = new FileTaskStore(Path.Combine(FileSystem.AppDataDirectory, "tasks"));

    private static string BaselinePath => Path.Combine(FileSystem.AppDataDirectory, "baseline.json");

    // ---- the release a task works with, remembered so a resumed task does not switch releases midway -----

    public static void RememberRelease(StepContext ctx, ReleaseService.Release release)
    {
        ctx.Set("release.tag", release.GitHub.Tag);
        ctx.Set("release.manifest", release.ManifestJson);
        ctx.Set("release.assets", string.Join('\n', release.GitHub.Assets.Select(a => $"{a.Name}\t{a.DownloadUrl}\t{a.Size}")));
    }

    public static ReleaseService.Release RecallRelease(StepContext ctx)
    {
        var assets = ctx.Require("release.assets").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .Select(p => new GitHubRelease.GitHubAsset(p[0], p[1], long.Parse(p[2])))
            .ToList();
        var json = ctx.Require("release.manifest");
        return new ReleaseService.Release(new GitHubRelease { Tag = ctx.Require("release.tag"), Assets = assets }, ReleaseManifest.Parse(json), json);
    }

    /// <summary>The backup with this id, which must exist and be verified (anything else stops the task).</summary>
    public static async Task<BackupRecord> RequireVerifiedBackupAsync(string id)
    {
        var record = (await BackupService.ListAsync()).FirstOrDefault(b => b.Id == id);
        if (record is not { Verified: true })
            throw new InvalidOperationException($"Backup {id} is missing or unverified; nothing was deleted. Run the task again to take a new backup.");
        return record;
    }

    // ---- known-good state ------------------------------------------------------------------------------

    public static GameFingerprint? Baseline => File.Exists(BaselinePath) ? GameFingerprint.Deserialize(File.ReadAllText(BaselinePath)) : null;

    public static void SaveBaseline(GameFingerprint fingerprint)
    {
        File.WriteAllText(BaselinePath, fingerprint.Serialize());
        AppLog.Write("Saved the known-good game state");
    }

    // ---- reboots ---------------------------------------------------------------------------------------

    /// <summary>Android's boot counter (Settings.Global.BOOT_COUNT), or -1 when it is not available.</summary>
    public static int BootCount
    {
        get
        {
            try
            {
                return Android.Provider.Settings.Global.GetInt(Android.App.Application.Context.ContentResolver, Android.Provider.Settings.Global.BootCount);
            }
            catch (Android.Provider.Settings.SettingNotFoundException)
            {
                return -1;
            }
        }
    }

    /// <summary>When this boot started, to the second (a fallback when the boot counter is missing).</summary>
    public static long BootTime => DateTimeOffset.UtcNow.ToUnixTimeSeconds() - Android.OS.SystemClock.ElapsedRealtime() / 1000;

    /// <summary>Marks the current boot as handled: no startup task is offered until the next reboot.</summary>
    public static void RecordBoot()
    {
        Preferences.Default.Set("handled_boot_count", BootCount);
        Preferences.Default.Set("handled_boot_time", BootTime);
    }
}
