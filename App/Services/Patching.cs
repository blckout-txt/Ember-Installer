using EmberInstaller.Logic;
using MelonLoader.Installer.Core;

namespace EmberInstaller.Services;

/// <summary>
/// Patches the game with LimeLoader Installer's patcher (Core/) and keeps the result in a cache keyed by game build,
/// Lime Loader version and signing key, so unchanged combinations are never patched twice.
/// </summary>
public static class Patching
{
    public static string CacheRoot => Path.Combine(FileSystem.AppDataDirectory, "patched");

    private sealed class Logger : IPatchLogger
    {
        public void Log(string message) => AppLog.Write("  [patcher] " + message);
    }

    public static string CacheKey(long versionCode, string limeLoaderVersion) =>
        PatchCache.Key(Game.Config.PackageName, versionCode, limeLoaderVersion, SigningKey.Id);

    /// <summary>The cached patched APKs for this combination, or null.</summary>
    public static List<string>? Cached(long versionCode, string limeLoaderVersion)
    {
        var dir = Path.Combine(CacheRoot, CacheKey(versionCode, limeLoaderVersion));
        var marker = Path.Combine(dir, "complete");
        if (!File.Exists(marker)) return null;
        var apks = File.ReadAllLines(marker).Select(name => Path.Combine(dir, name)).ToList();
        return apks.Count > 0 && apks.All(File.Exists) ? apks : null;
    }

    /// <summary>Patches the given original APKs (base first) and stores the result in the cache.</summary>
    public static async Task<List<string>> PatchAsync(IReadOnlyList<string> originalApks, string limeLoaderZip, long versionCode, string limeLoaderVersion)
    {
        var key = CacheKey(versionCode, limeLoaderVersion);
        var temp = Path.Combine(FileSystem.CacheDirectory, "patch-temp");
        var output = Path.Combine(FileSystem.CacheDirectory, "patch-output");
        foreach (var d in new[] { temp, output })
            if (Directory.Exists(d)) Directory.Delete(d, true);
        Directory.CreateDirectory(output);

        var baseApk = originalApks[0];
        var arm64 = originalApks.Skip(1).FirstOrDefault(p => Path.GetFileName(p).Contains("arm64", StringComparison.Ordinal)) ?? "";
        var extra = originalApks.Skip(1).Where(p => p != arm64).ToArray();
        var args = new PatchArguments(baseApk, arm64, extra, output, temp, limeLoaderZip,
            Path.Combine(temp, "unity.bin"), null, Game.Config.PackageName, originalApks.Count > 1)
        {
            SigningPem = SigningKey.Pem,
        };

        AppLog.Write($"Patching {Game.Config.PackageName} {versionCode} with Lime Loader {limeLoaderVersion}");
        bool ok = await Task.Run(() => new Patcher(args, new Logger()).Run());
        if (!ok) throw new InvalidOperationException("Patching failed; the log has the patcher's output");

        var patched = new List<string> { Path.Combine(output, "base.apk") };
        patched.AddRange(originalApks.Skip(1).Select(p => Path.Combine(output, Path.GetFileName(p))));
        if (!patched.All(File.Exists)) throw new FileNotFoundException("The patcher did not produce every APK");

        // Into the cache: a marker listing the files is written last, so a half-copied entry never counts
        var cacheDir = Path.Combine(CacheRoot, key);
        if (Directory.Exists(cacheDir)) Directory.Delete(cacheDir, true);
        Directory.CreateDirectory(cacheDir);
        foreach (var apk in patched) File.Copy(apk, Path.Combine(cacheDir, Path.GetFileName(apk)));
        await File.WriteAllLinesAsync(Path.Combine(cacheDir, "complete"), patched.Select(Path.GetFileName)!);
        Directory.Delete(output, true);
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        AppLog.Write($"Patched build cached as {key}");
        return Cached(versionCode, limeLoaderVersion)!;
    }

    /// <summary>Deletes cache entries for other Lime Loader versions or keys (a new Lime Loader invalidates them).</summary>
    public static void InvalidateExcept(string limeLoaderVersion)
    {
        if (!Directory.Exists(CacheRoot)) return;
        var keys = Directory.GetDirectories(CacheRoot).Select(Path.GetFileName).OfType<string>();
        foreach (var stale in PatchCache.Stale(keys, Game.Config.PackageName, limeLoaderVersion, SigningKey.Id))
        {
            Directory.Delete(Path.Combine(CacheRoot, stale), true);
            AppLog.Write($"Removed stale patched build {stale}");
        }
    }

    public static void ClearCache()
    {
        if (Directory.Exists(CacheRoot)) Directory.Delete(CacheRoot, true);
        AppLog.Write("Cleared the patched-APK cache");
    }
}
