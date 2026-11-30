using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>
/// The startup task, after every reboot (once confirmed): the store reinstall refreshes the game's Meta sign-in and
/// picks up game updates, then the modded game is put back. Every step is saved, so it resumes after the app is
/// killed, the headset sleeps or the app crashes, and nothing is uninstalled without a verified backup.
/// </summary>
public static class StartupFlow
{
    public const string Kind = "startup";
    private const string UpdateNoticeKey = "update_notice";

    private static GameConfig Config => Game.Config;

    public static TaskRunner CreateRunner() => new(Kind, Steps(), Tasks.Store, AppLog.Write);

    /// <summary>Set when a game update has no supported mod release yet; shown on the Home page.</summary>
    public static string? UpdateNotice
    {
        get => Preferences.Default.Get<string?>(UpdateNoticeKey, null);
        set
        {
            if (value == null) Preferences.Default.Remove(UpdateNoticeKey);
            else Preferences.Default.Set(UpdateNoticeKey, value);
        }
    }

    private static IReadOnlyList<TaskStep> Steps() =>
    [
        new("connect", "Connect to the headset", async (_, _) =>
        {
            if (!await Adb.EnsureConnectedAsync())
                throw new InvalidOperationException("The headset is not connected. Reconnect it on the Home page.");
        }),

        new("backup", "Back up the game and Lime Loader's folder", async (ctx, token) =>
        {
            var baseline = Tasks.Baseline ?? throw new InvalidOperationException("Setup has not finished; run setup first.");
            var record = await BackupService.CreateAsync(BackupKind.StartupTask,
                [BackupService.DataPart, BackupService.ObbPart, BackupService.LimePart], baseline.VersionCode, ctx.Progress, token);
            ctx.Set("backup", record.Id);
        }),

        new("uninstall", "Uninstall the modded game", async (ctx, _) =>
        {
            await Tasks.RequireVerifiedBackupAsync(ctx.Require("backup"));
            if (await DeviceGame.GetInstalledAsync() is { Patched: true })
                await Adb.UninstallAsync(Config.PackageName);
        }),

        new("store", "Reinstall the game from the Meta store", async (ctx, token) =>
        {
            if (await DeviceGame.GetInstalledAsync() is { Patched: false }) return;
            if (ctx.Get("storeOpened") == null)
            {
                await StoreLauncher.OpenAsync();
                ctx.Set("storeOpened", "1");
            }

            ctx.Progress($"Install {Config.GameName} in the store. This continues by itself once it is installed.");
            while (await DeviceGame.GetInstalledAsync() is not { Patched: false })
                await Task.Delay(5000, token);
            ctx.Log("The store build is installed");
        }),

        new("vanilla-launch", "Run the store game to refresh the Meta sign-in", async (ctx, token) =>
        {
            var game = await DeviceGame.GetInstalledAsync() ?? throw new InvalidOperationException("The game is not installed");
            ctx.Set("versionCode", game.VersionCode.ToString());
            ctx.Set("versionName", game.VersionName);
            await DeviceGame.LaunchAsync();
            try
            {
                for (int left = Settings.LaunchSeconds; left > 0; left--)
                {
                    ctx.Progress($"The game is running so it can sign in ({left} s)...");
                    await Task.Delay(1000, token);
                }
            }
            finally
            {
                await DeviceGame.ForceStopAsync();
            }

            ctx.Log($"Store build: {game.VersionName} (versionCode {game.VersionCode})");
        }),

        new("patched-build", "Get the patched build", async (ctx, token) =>
        {
            var baseline = Tasks.Baseline!;
            long versionCode = long.Parse(ctx.Require("versionCode"));
            var lime = ModInstaller.Current?.LimeLoaderVersion ?? "";
            var cached = lime.Length > 0 ? Patching.Cached(versionCode, lime) : null;
            if (StartupDecisions.ChoosePatchSource(baseline.VersionCode, versionCode, cached != null) == PatchSource.Cache)
            {
                ctx.Set("patchedApks", string.Join('\n', cached!));
                ctx.Log("Same game build: using the cached patched build");
                return;
            }

            ctx.Log(versionCode != baseline.VersionCode
                ? $"The game updated (versionCode {baseline.VersionCode} → {versionCode}): patching the new build"
                : "No cached patched build: patching again");
            var game = await DeviceGame.GetInstalledAsync() ?? throw new InvalidOperationException("The game is not installed");
            var apks = await DeviceGame.PullApksAsync(game, DeviceGame.OriginalsDirectory(versionCode));
            DeviceGame.KeepOriginals(versionCode, apks);
            ctx.Set("libIl2CppSha512", DeviceGame.LibIl2CppSha512(apks));

            // Patch with the newest release's Lime Loader (this build may need a newer one)
            var release = await ReleaseService.LatestAsync(token);
            Tasks.RememberRelease(ctx, release);
            var loader = await ReleaseService.DownloadAsync(release, Config.LoaderAssetName(release.Manifest.LimeLoaderVersionText), ctx.Progress, token);
            ctx.Progress("Patching (this takes a few minutes)...");
            var patched = await Patching.PatchAsync(apks, loader, versionCode, release.Manifest.LimeLoaderVersionText);
            Patching.InvalidateExcept(release.Manifest.LimeLoaderVersionText);
            ctx.Set("patchedApks", string.Join('\n', patched));
            ctx.Set("limeLoaderVersion", release.Manifest.LimeLoaderVersionText);
        }),

        new("install-patched", "Install the patched build", async (ctx, _) =>
        {
            if (await DeviceGame.GetInstalledAsync() is { Patched: false })
                await Adb.UninstallAsync(Config.PackageName); // the store build is signed differently
            await Adb.InstallAsync(ctx.Require("patchedApks").Split('\n'));
            await DeviceGame.GrantStorageAsync();
        }),

        new("restore", "Restore the game's data", async (ctx, token) =>
        {
            var backup = await Tasks.RequireVerifiedBackupAsync(ctx.Require("backup"));
            await BackupService.RestoreAsync(backup, [BackupService.DataPart, BackupService.ObbPart], ctx.Progress, token);
        }),

        new("interop", "Place the release's interop assemblies", async (ctx, token) =>
        {
            // Only after a re-patch, and only when the release was built for exactly this game binary
            var release = Tasks.RecallRelease(ctx);
            if (CompatibilityCheck.Check(release.Manifest, long.Parse(ctx.Require("versionCode")), ctx.Require("libIl2CppSha512")) != Compatibility.Supported)
            {
                ctx.Log("The latest release was not built for this game build; Lime Loader generates the assemblies itself");
                return;
            }

            var mod = await ReleaseService.DownloadAsync(release, Config.ModAssetName(release.Manifest.ModVersionText), ctx.Progress, token);
            await ModInstaller.InstallAsync(mod, release.Manifest, interopOnly: true, ctx.Progress, token);
        }, SkipIf: ctx => ctx.Get("libIl2CppSha512") == null),

        new("lime-launch", "Start the game once for Lime Loader", async (ctx, token) =>
        {
            if (!await DeviceGame.LaunchUntilLimeReadyAsync(TimeSpan.FromMinutes(15), ctx.Progress, token))
                throw new InvalidOperationException($"Lime Loader could not prepare its files. See {Config.LatestLogPath}.");
        }),

        new("detect", "Check for a game update", async (ctx, token) =>
        {
            var baseline = Tasks.Baseline!;
            var game = await DeviceGame.GetInstalledAsync() ?? throw new InvalidOperationException("The game is not installed");
            // Lime Loader records libil2cpp.so's SHA-512 in Config.cfg, so the hash is known even without pulling the APK
            var probe = await DeviceGame.FingerprintAsync(game, "");
            var libHash = ctx.Get("libIl2CppSha512") ?? probe.RecordedAssemblyHash;
            var current = await DeviceGame.FingerprintAsync(game, libHash);
            var signals = UpdateDetection.Compare(baseline, current);
            if (signals.Count == 0)
            {
                ctx.Log("No game update");
                return;
            }

            ctx.Log("Game update detected: " + string.Join(", ", signals));
            Patching.InvalidateExcept(ModInstaller.Current?.LimeLoaderVersion ?? ctx.Get("limeLoaderVersion") ?? "");
            var release = await ReleaseService.LatestAsync(token);
            Tasks.RememberRelease(ctx, release);
            var decision = StartupDecisions.ForGameUpdate(signals, CompatibilityCheck.Check(release.Manifest, game.VersionCode, libHash));
            if (decision == ModUpdateDecision.UpdateMod)
            {
                var mod = await ReleaseService.DownloadAsync(release, Config.ModAssetName(release.Manifest.ModVersionText), ctx.Progress, token);
                await ModInstaller.InstallAsync(mod, release.Manifest, interopOnly: false, ctx.Progress, token);
                Tasks.SaveBaseline(await DeviceGame.FingerprintAsync(game, libHash));
                UpdateNotice = null;
                ctx.Log($"Updated {Config.ModName} to {release.Manifest.ModVersionText} for the new game version");
            }
            else
            {
                UpdateNotice = $"{Config.GameName} updated to {game.VersionName} (versionCode {game.VersionCode}), and the latest {Config.ModName} " +
                               $"({release.Manifest.ModVersionText}) does not support it yet. Keep playing modded (the mod may not work), or switch to the unmodded game.";
                Preferences.Default.Set("pending_fingerprint", current.Serialize());
                ctx.Log("No release supports this game build yet; asking what to do");
            }
        }),

        new("verify", $"Check the {Config.ModName} files", async (ctx, token) =>
        {
            var problems = await ModInstaller.VerifyAsync();
            if (problems.Count == 0)
            {
                ctx.Log("Mod files match the install manifest");
                return;
            }

            ctx.Log($"Repairing {problems.Count} mod file(s): {string.Join(", ", problems.Take(5))}");
            var release = await ReleaseService.LatestAsync(token);
            var installed = ModInstaller.Current;
            if (installed == null || release.Manifest.ModVersionText != installed.ModVersion)
                throw new InvalidOperationException("The mod files differ from what was installed, and that release is no longer the latest. Check for updates.");
            var mod = await ReleaseService.DownloadAsync(release, Config.ModAssetName(release.Manifest.ModVersionText), ctx.Progress, token);
            await ModInstaller.InstallAsync(mod, release.Manifest, interopOnly: false, ctx.Progress, token);
            if ((await ModInstaller.VerifyAsync()).Count > 0) throw new IOException("The mod files still do not match after reinstalling them");
        }, SkipIf: _ => ModInstaller.Current == null),

        new("finish", "Finish", (_, _) =>
        {
            Tasks.RecordBoot();
            Preferences.Default.Remove("snooze_until");
            return Task.CompletedTask;
        }),
    ];

    /// <summary>"Keep playing modded" after an unsupported update: the new build becomes the known-good state.</summary>
    public static void KeepModded()
    {
        var pending = GameFingerprint.Deserialize(Preferences.Default.Get<string?>("pending_fingerprint", null));
        if (pending != null) Tasks.SaveBaseline(pending);
        Preferences.Default.Remove("pending_fingerprint");
        UpdateNotice = null;
    }
}
