using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>"Switch to the unmodded game": puts the store build back, keeping the game's data.</summary>
public static class VanillaFlow
{
    public const string Kind = "vanilla";
    private static GameConfig Config => Game.Config;

    public static TaskRunner CreateRunner() => new(Kind,
    [
        new("connect", "Connect to the headset", async (_, _) =>
        {
            if (!await Adb.EnsureConnectedAsync()) throw new InvalidOperationException("The headset is not connected");
        }),
        new("backup", "Back up the game's data", async (ctx, token) =>
        {
            var game = await DeviceGame.GetInstalledAsync() ?? throw new InvalidOperationException("The game is not installed");
            ctx.Set("versionCode", game.VersionCode.ToString());
            var record = await BackupService.CreateAsync(BackupKind.Manual, [BackupService.DataPart, BackupService.ObbPart], game.VersionCode, ctx.Progress, token);
            ctx.Set("backup", record.Id);
        }),
        new("replace", "Put the store build back", async (ctx, token) =>
        {
            await Tasks.RequireVerifiedBackupAsync(ctx.Require("backup"));
            var originals = DeviceGame.KeptOriginals(long.Parse(ctx.Require("versionCode")));
            if (await DeviceGame.GetInstalledAsync() is { Patched: true }) await Adb.UninstallAsync(Config.PackageName);
            if (originals != null)
            {
                await Adb.InstallAsync(originals);
                return;
            }

            // No copy of this store build: reinstall it from the store
            await StoreLauncher.OpenAsync();
            ctx.Progress($"Install {Config.GameName} in the store. This continues by itself once it is installed.");
            while (await DeviceGame.GetInstalledAsync() is not { Patched: false }) await Task.Delay(5000, token);
        }),
        new("restore", "Restore the game's data", async (ctx, token) =>
        {
            var backup = await Tasks.RequireVerifiedBackupAsync(ctx.Require("backup"));
            await BackupService.RestoreAsync(backup, [BackupService.DataPart, BackupService.ObbPart], ctx.Progress, token);
        }),
        new("finish", "Finish", (_, _) =>
        {
            // Unmodded from now on: no startup task until setup runs again
            Settings.SetupComplete = false;
            StartupFlow.UpdateNotice = null;
            AppLog.Write("Switched to the unmodded game");
            return Task.CompletedTask;
        }),
    ], Tasks.Store, AppLog.Write);
}
