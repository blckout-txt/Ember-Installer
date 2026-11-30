using System.IO.Compression;
using System.Security.Cryptography;
using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>The game on the headset, through <see cref="Adb"/>.</summary>
public static class DeviceGame
{
    private static GameConfig Config => Game.Config;
    private static string Q(string path) => DevicePath.Quote(path);

    /// <param name="Patched">The installed build is Lime Loader's patched (debuggable) one.</param>
    public sealed record Installed(long VersionCode, string VersionName, IReadOnlyList<string> ApkPaths, bool Patched);

    /// <summary>The installed game, or null when it is not installed.</summary>
    public static async Task<Installed?> GetInstalledAsync()
    {
        var paths = await Adb.ShellRawAsync($"pm path {Config.PackageName}");
        if (paths.ExitCode != 0) return null;
        var apks = DeviceOutput.PackagePaths(paths.Output);
        if (apks.Count == 0) return null;
        var dumpsys = await Adb.ShellAsync($"dumpsys package {Config.PackageName}");
        var version = DeviceOutput.PackageVersion(dumpsys) ?? throw new IOException("Could not read the game's version");
        return new Installed(version.VersionCode, version.VersionName, apks, DeviceOutput.IsDebuggable(dumpsys));
    }

    /// <summary>Copies the installed APKs (base and splits) into <paramref name="directory"/>.</summary>
    public static async Task<List<string>> PullApksAsync(Installed game, string directory)
    {
        Directory.CreateDirectory(directory);
        var local = new List<string>();
        foreach (var apk in game.ApkPaths)
        {
            var target = Path.Combine(directory, Path.GetFileName(apk));
            await Adb.PullAsync(apk, target);
            local.Add(target);
        }

        return local;
    }

    /// <summary>SHA-512 of lib/arm64-v8a/libil2cpp.so in a set of APKs (base or the arm64 split), uppercase hex.</summary>
    public static string LibIl2CppSha512(IEnumerable<string> localApks)
    {
        foreach (var apk in localApks)
        {
            using var zip = ZipFile.OpenRead(apk);
            var entry = zip.GetEntry("lib/arm64-v8a/libil2cpp.so");
            if (entry == null) continue;
            using var stream = entry.Open();
            return Convert.ToHexString(SHA512.HashData(stream));
        }

        throw new InvalidDataException("None of the game's APKs contains lib/arm64-v8a/libil2cpp.so");
    }

    /// <summary>The store build's APKs this installer kept from an earlier setup, if it has them for this version.</summary>
    public static List<string>? KeptOriginals(long versionCode)
    {
        var dir = OriginalsDirectory(versionCode);
        var list = Path.Combine(dir, "apks.txt");
        if (!File.Exists(list)) return null;
        var apks = File.ReadAllLines(list).Select(name => Path.Combine(dir, name)).ToList();
        return apks.Count > 0 && apks.All(File.Exists) ? apks : null;
    }

    public static string OriginalsDirectory(long versionCode) => Path.Combine(FileSystem.AppDataDirectory, "original", $"vc{versionCode}");

    /// <summary>Records a complete copy of the store build's APKs for <see cref="KeptOriginals"/>.</summary>
    public static void KeepOriginals(long versionCode, IEnumerable<string> apks) =>
        File.WriteAllLines(Path.Combine(OriginalsDirectory(versionCode), "apks.txt"), apks.Select(Path.GetFileName)!);

    /// <summary>True when an APK carries Lime Loader's patch marker.</summary>
    public static bool IsPatched(IEnumerable<string> localApks) =>
        localApks.Any(apk =>
        {
            using var zip = ZipFile.OpenRead(apk);
            return zip.GetEntry("assets/lemon_patch_date.txt") != null;
        });

    /// <summary>relative path → sha256 for every file under a device folder (empty if it does not exist).</summary>
    public static async Task<Dictionary<string, string>> HashTreeAsync(string directory)
    {
        var result = await Adb.ShellRawAsync($"[ -d {Q(directory)} ] && cd {Q(directory)} && find . -type f -exec sha256sum {{}} +");
        return result.ExitCode == 0 ? DeviceOutput.HashList(result.Output) : new Dictionary<string, string>();
    }

    /// <summary>The fingerprint of the installed build and Lime Loader's cache for it.</summary>
    public static async Task<GameFingerprint> FingerprintAsync(Installed game, string libIl2CppSha512)
    {
        var cfg = await Adb.ShellRawAsync($"cat {Q(Config.GeneratorConfigPath)}");
        var recorded = cfg.ExitCode == 0 ? DeviceOutput.GeneratorConfig(cfg.Output).GameAssemblyHash : "";
        var assemblies = await HashTreeAsync(Config.Il2CppAssembliesPath);
        return new GameFingerprint
        {
            VersionCode = game.VersionCode,
            VersionName = game.VersionName,
            LibIl2CppSha512 = libIl2CppSha512,
            RecordedAssemblyHash = recorded,
            Il2CppAssemblies = assemblies.Where(kv => !kv.Key.Contains('/')).ToDictionary(kv => kv.Key, kv => kv.Value),
        };
    }

    public static async Task LaunchAsync()
    {
        var resolved = await Adb.ShellRawAsync($"cmd package resolve-activity --brief {Config.PackageName}");
        var activity = DeviceOutput.LauncherActivity(resolved.Output);
        var command = activity != null
            ? $"am start -n {Q(activity)}"
            : $"monkey -p {Config.PackageName} -c android.intent.category.LAUNCHER 1";
        await Adb.ShellAsync(command);
        AppLog.Write("Launched the game");
    }

    public static async Task ForceStopAsync()
    {
        await Adb.ShellAsync($"am force-stop {Config.PackageName}");
        AppLog.Write("Closed the game");
    }

    /// <summary>
    /// Launches the patched game and waits until a Latest.log written by this launch says the interop assemblies are
    /// ready (or that generation failed), then closes the game.
    /// </summary>
    public static async Task<bool> LaunchUntilLimeReadyAsync(TimeSpan timeout, Action<string> progress, CancellationToken token)
    {
        var log = Q(Config.LatestLogPath);
        long before = await ModifiedAsync(log);
        await LaunchAsync();
        var until = DateTime.UtcNow + timeout;
        try
        {
            while (DateTime.UtcNow < until)
            {
                await Task.Delay(3000, token);
                if (await ModifiedAsync(log) <= before) { progress("Waiting for Lime Loader to start..."); continue; }
                var text = await Adb.ShellRawAsync($"cat {log}");
                var ready = DeviceOutput.LimeReady(text.Output, Config);
                if (ready == true) return true;
                if (ready == false) return false;
                progress("Lime Loader is preparing its files...");
            }

            throw new TimeoutException("Lime Loader did not finish preparing its files in time. Its log is " + Config.LatestLogPath);
        }
        finally
        {
            await ForceStopAsync();
        }
    }

    private static async Task<long> ModifiedAsync(string quotedPath)
    {
        var stat = await Adb.ShellRawAsync($"stat -c %Y {quotedPath}");
        return stat.ExitCode == 0 && long.TryParse(stat.Output.Trim(), out var t) ? t : 0;
    }

    /// <summary>
    /// The patched game reads and writes shared storage (Lime Loader's folder): grant it storage access. Some of
    /// these are no-ops on newer Android versions, so failures are logged, not fatal.
    /// </summary>
    public static async Task GrantStorageAsync()
    {
        foreach (var command in new[]
                 {
                     $"pm grant {Config.PackageName} android.permission.READ_EXTERNAL_STORAGE",
                     $"pm grant {Config.PackageName} android.permission.WRITE_EXTERNAL_STORAGE",
                     $"appops set --uid {Config.PackageName} MANAGE_EXTERNAL_STORAGE allow",
                 })
        {
            var result = await Adb.ShellRawAsync(command);
            if (result.ExitCode != 0) AppLog.Write($"({command}: {(result.Error + result.Output).Trim()})");
        }
    }
}
