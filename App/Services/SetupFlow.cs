using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>
/// First-run setup: from the store game to a patched game with the mod installed, a known-good baseline and verified
/// backups. Every step can run again safely (after a crash the interrupted step starts over), and progress is saved
/// after each one.
/// </summary>
public static class SetupFlow
{
    public const string Kind = "setup";

    private static GameConfig Config => Game.Config;

    public static TaskRunner CreateRunner() => new(Kind, Steps(), Tasks.Store, AppLog.Write);

    private static IReadOnlyList<TaskStep> Steps() =>
    [
        new("connect", "Connect to the headset", async (ctx, _) =>
        {
            if (!await Adb.EnsureConnectedAsync())
                throw new InvalidOperationException("The headset is not connected. Pair it on the Home page first.");
        }),

        new("game", $"Find {Config.GameName}", async (ctx, _) =>
        {
            var game = await DeviceGame.GetInstalledAsync()
                       ?? throw new InvalidOperationException($"{Config.GameName} is not installed. Install it from the Meta store, then run setup again.");
            ctx.Set("versionCode", game.VersionCode.ToString());
            ctx.Set("versionName", game.VersionName);
            ctx.Log($"Installed: {Config.PackageName} {game.VersionName} (versionCode {game.VersionCode}), {game.ApkPaths.Count} APK(s)");
        }),

        new("pull", "Copy the game's APKs", async (ctx, _) =>
        {
            var game = await DeviceGame.GetInstalledAsync() ?? throw new InvalidOperationException("The game is no longer installed");
            List<string> apks;
            if (game.Patched)
            {
                // Re-running setup over a patched game: patch from the store build kept the first time
                apks = DeviceGame.KeptOriginals(game.VersionCode)
                       ?? throw new InvalidOperationException("The installed game is already patched and the installer has no copy of the original build. Reinstall the game from the Meta store, then run setup again.");
                ctx.Log("The installed game is patched; using the original build kept from an earlier setup");
            }
            else
            {
                apks = await DeviceGame.PullApksAsync(game, DeviceGame.OriginalsDirectory(game.VersionCode));
                if (DeviceGame.IsPatched(apks))
                    throw new InvalidOperationException("The installed game is already patched. Reinstall it from the Meta store so setup starts from the original.");
                DeviceGame.KeepOriginals(game.VersionCode, apks);
            }

            var hash = DeviceGame.LibIl2CppSha512(apks);
            ctx.Set("originalApks", string.Join('\n', apks));
            ctx.Set("libIl2CppSha512", hash);
            ctx.Log($"libil2cpp.so SHA-512: {hash[..16]}...");
        }),

        new("backup-vanilla", "Back up the game's data", async (ctx, token) =>
        {
            var record = await BackupService.CreateAsync(BackupKind.Vanilla, [BackupService.DataPart, BackupService.ObbPart],
                long.Parse(ctx.Require("versionCode")), ctx.Progress, token);
            ctx.Set("vanillaBackup", record.Id);
        }),

        new("release", $"Find a compatible {Config.ModName} release", async (ctx, token) =>
        {
            var release = await ReleaseService.LatestAsync(token);
            var compatibility = CompatibilityCheck.Check(release.Manifest, long.Parse(ctx.Require("versionCode")), ctx.Require("libIl2CppSha512"));
            if (compatibility != Compatibility.Supported)
                throw new InvalidOperationException(compatibility == Compatibility.UnsupportedVersionCode
                    ? $"{Config.ModName} {release.Manifest.ModVersionText} supports game versionCodes {string.Join(", ", release.Manifest.GameVersionCodes)}, not {ctx.Require("versionCode")}. Wait for a {Config.ModName} release for this game version; your game is unchanged."
                    : $"{Config.ModName} {release.Manifest.ModVersionText} was built for a different build of this game version. Wait for a new release; your game is unchanged.");
            Tasks.RememberRelease(ctx, release);
            ctx.Log($"{Config.ModName} {release.Manifest.ModVersionText} supports this game");
        }),

        new("download", "Download Lime Loader and the mod", async (ctx, token) =>
        {
            var release = Tasks.RecallRelease(ctx);
            var m = release.Manifest;
            ctx.Set("loaderZip", await ReleaseService.DownloadAsync(release, Config.LoaderAssetName(m.LimeLoaderVersionText), ctx.Progress, token));
            ctx.Set("modZip", await ReleaseService.DownloadAsync(release, Config.ModAssetName(m.ModVersionText), ctx.Progress, token));
        }),

        new("patch", "Patch the game with Lime Loader", async (ctx, _) =>
        {
            var release = Tasks.RecallRelease(ctx);
            long versionCode = long.Parse(ctx.Require("versionCode"));
            var lime = release.Manifest.LimeLoaderVersionText;
            var patched = Patching.Cached(versionCode, lime);
            if (patched != null) ctx.Log("Using the cached patched build");
            else
            {
                ctx.Progress("Patching (this takes a few minutes)...");
                patched = await Patching.PatchAsync(ctx.Require("originalApks").Split('\n'), ctx.Require("loaderZip"), versionCode, lime);
            }

            ctx.Set("patchedApks", string.Join('\n', patched));
        }),

        new("replace", "Replace the game with the patched build", async (ctx, _) =>
        {
            // Only with a verified backup of the data the uninstall deletes
            await Tasks.RequireVerifiedBackupAsync(ctx.Require("vanillaBackup"));
            // The store build and the patched one are signed differently, so the store build has to go first. A
            // patched build (from an earlier run) is replaced in place: same signing key.
            if (await DeviceGame.GetInstalledAsync() is { Patched: false })
            {
                ctx.Progress("Uninstalling the original...");
                await Adb.UninstallAsync(Config.PackageName);
            }

            ctx.Progress("Installing the patched build...");
            await Adb.InstallAsync(ctx.Require("patchedApks").Split('\n'));
            await DeviceGame.GrantStorageAsync();
        }),

        new("restore", "Restore the game's data", async (ctx, token) =>
        {
            var backup = await Tasks.RequireVerifiedBackupAsync(ctx.Require("vanillaBackup"));
            await BackupService.RestoreAsync(backup, [BackupService.DataPart, BackupService.ObbPart], ctx.Progress, token);
        }),

        new("interop", "Place the prepared interop assemblies", async (ctx, token) =>
        {
            var release = Tasks.RecallRelease(ctx);
            var placed = await ModInstaller.InstallAsync(ctx.Require("modZip"), release.Manifest, interopOnly: true, ctx.Progress, token);
            ctx.Log(placed.Count > 0
                ? $"Placed {placed.Count} interop files from the release; Lime Loader can skip generating them"
                : "The release has no interop assemblies; Lime Loader generates them on first launch");
        }),

        new("first-launch", "Start the game once for Lime Loader", async (ctx, token) =>
        {
            ctx.Progress("Starting the game. Put the headset on if you like; it closes by itself.");
            if (!await DeviceGame.LaunchUntilLimeReadyAsync(TimeSpan.FromMinutes(15), ctx.Progress, token))
                throw new InvalidOperationException($"Lime Loader could not prepare its files. See {Config.LatestLogPath}.");
        }),

        new("baseline", "Record the game's known-good state", async (ctx, _) =>
        {
            var game = await DeviceGame.GetInstalledAsync() ?? throw new InvalidOperationException("The game is not installed");
            var fingerprint = await DeviceGame.FingerprintAsync(game, ctx.Require("libIl2CppSha512"));
            Tasks.SaveBaseline(fingerprint);
            ctx.Log($"Baseline: versionCode {fingerprint.VersionCode}, {fingerprint.Il2CppAssemblies.Count} interop assemblies");
        }),

        new("backup-modded", "Back up the modded game", async (ctx, token) =>
        {
            var record = await BackupService.CreateAsync(BackupKind.Modded,
                [BackupService.DataPart, BackupService.ObbPart, BackupService.LimePart], long.Parse(ctx.Require("versionCode")), ctx.Progress, token);
            ctx.Set("moddedBackup", record.Id);
        }),

        new("install-mod", $"Install {Config.ModName}", async (ctx, token) =>
        {
            var release = Tasks.RecallRelease(ctx);
            await ModInstaller.InstallAsync(ctx.Require("modZip"), release.Manifest, interopOnly: false, ctx.Progress, token);
            Settings.SetupComplete = true;
            Tasks.RecordBoot(); // this boot needs no startup task
        }),
    ];
}
