using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>
/// Installs the latest release. A new mod release reinstalls the mod files only; a new Lime Loader re-patches the game
/// from the store build the installer kept and installs it over the patched one (same signing key, so the game and
/// its data stay in place), then installs the mod.
/// </summary>
public static class UpdateFlow
{
    public const string Kind = "update";
    private static GameConfig Config => Game.Config;

    private static bool NeedsLoader(StepContext ctx) => ctx.Get("kind") == nameof(UpdateKind.LoaderAndMod);

    public static TaskRunner CreateRunner() => new(Kind,
    [
        new("connect", "Connect to the headset", async (_, _) =>
        {
            if (!await Adb.EnsureConnectedAsync()) throw new InvalidOperationException("The headset is not connected");
        }),

        new("release", "Check the latest release", async (ctx, token) =>
        {
            var installed = ModInstaller.Current ?? throw new InvalidOperationException("Nothing is installed yet; run setup");
            var baseline = Tasks.Baseline ?? throw new InvalidOperationException("Setup has not finished");
            var release = await ReleaseService.LatestAsync(token);
            var kind = UpdatePlanner.Plan(installed.ModVersion, installed.LimeLoaderVersion, release.Manifest, baseline.VersionCode, baseline.LibIl2CppSha512);
            if (kind == UpdateKind.Incompatible)
                throw new InvalidOperationException($"{Config.ModName} {release.Manifest.ModVersionText} does not support the installed game build; nothing was changed.");
            Tasks.RememberRelease(ctx, release);
            ctx.Set("kind", kind.ToString());
            ctx.Log(kind == UpdateKind.UpToDate ? "Already up to date" : $"Updating to {Config.ModName} {release.Manifest.ModVersionText} ({kind})");
        }),

        new("backup", "Back up the modded game", async (ctx, token) =>
        {
            var record = await BackupService.CreateAsync(BackupKind.Modded,
                [BackupService.DataPart, BackupService.ObbPart, BackupService.LimePart], Tasks.Baseline!.VersionCode, ctx.Progress, token);
            ctx.Set("backup", record.Id);
        }, SkipIf: ctx => ctx.Get("kind") == nameof(UpdateKind.UpToDate)),

        new("download", "Download the release", async (ctx, token) =>
        {
            var release = Tasks.RecallRelease(ctx);
            var m = release.Manifest;
            ctx.Set("modZip", await ReleaseService.DownloadAsync(release, Config.ModAssetName(m.ModVersionText), ctx.Progress, token));
            if (NeedsLoader(ctx))
                ctx.Set("loaderZip", await ReleaseService.DownloadAsync(release, Config.LoaderAssetName(m.LimeLoaderVersionText), ctx.Progress, token));
        }, SkipIf: ctx => ctx.Get("kind") == nameof(UpdateKind.UpToDate)),

        new("repatch", "Patch the game with the new Lime Loader", async (ctx, _) =>
        {
            var release = Tasks.RecallRelease(ctx);
            long versionCode = Tasks.Baseline!.VersionCode;
            var lime = release.Manifest.LimeLoaderVersionText;
            var patched = Patching.Cached(versionCode, lime);
            if (patched == null)
            {
                var originals = DeviceGame.KeptOriginals(versionCode)
                                ?? throw new InvalidOperationException("The installer has no copy of this game build's store APK. Run the startup task, which re-patches from the store build.");
                ctx.Progress("Patching (this takes a few minutes)...");
                patched = await Patching.PatchAsync(originals, ctx.Require("loaderZip"), versionCode, lime);
            }

            Patching.InvalidateExcept(lime);
            ctx.Progress("Installing the new patched build...");
            await Tasks.RequireVerifiedBackupAsync(ctx.Require("backup"));
            await Adb.InstallAsync(patched); // install -r over the patched build: same key, data stays
            await DeviceGame.GrantStorageAsync();
        }, SkipIf: ctx => !NeedsLoader(ctx)),

        new("install-mod", $"Install the new {Config.ModName}", async (ctx, token) =>
        {
            var release = Tasks.RecallRelease(ctx);
            await ModInstaller.InstallAsync(ctx.Require("modZip"), release.Manifest, interopOnly: false, ctx.Progress, token);
        }, SkipIf: ctx => ctx.Get("kind") == nameof(UpdateKind.UpToDate)),

        new("lime-launch", "Start the game once for Lime Loader", async (ctx, token) =>
        {
            if (!await DeviceGame.LaunchUntilLimeReadyAsync(TimeSpan.FromMinutes(15), ctx.Progress, token))
                throw new InvalidOperationException($"Lime Loader could not prepare its files. See {Config.LatestLogPath}.");
            var game = await DeviceGame.GetInstalledAsync() ?? throw new InvalidOperationException("The game is not installed");
            Tasks.SaveBaseline(await DeviceGame.FingerprintAsync(game, Tasks.Baseline!.LibIl2CppSha512));
        }, SkipIf: ctx => ctx.Get("kind") == nameof(UpdateKind.UpToDate)),
    ], Tasks.Store, AppLog.Write);
}
