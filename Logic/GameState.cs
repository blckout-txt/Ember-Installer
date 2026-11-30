using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EmberInstaller.Logic;

/// <summary>
/// What identifies the installed game build and Lime Loader's cache for it. Taken after setup as the known-good
/// baseline, and again on every launch and after every startup task.
/// </summary>
public sealed class GameFingerprint
{
    public long VersionCode { get; init; }
    public string VersionName { get; init; } = "";

    /// <summary>SHA-512 of libil2cpp.so in the installed APK, uppercase hex (what release.json calls il2cppAssemblyHash).</summary>
    public string LibIl2CppSha512 { get; init; } = "";

    /// <summary>The GameAssemblyHash Lime Loader recorded in Config.cfg ("" when there is none yet).</summary>
    public string RecordedAssemblyHash { get; init; } = "";

    /// <summary>Il2CppAssemblies: file name → sha256.</summary>
    public Dictionary<string, string> Il2CppAssemblies { get; init; } = new(StringComparer.Ordinal);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public string Serialize() => JsonSerializer.Serialize(this, Json);
    public static GameFingerprint? Deserialize(string? json) => string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<GameFingerprint>(json, Json);
}

public enum UpdateSignal
{
    VersionCode,
    LibIl2CppHash,
    RecordedAssemblyHash,
    Il2CppAssemblies,
}

public static class UpdateDetection
{
    /// <summary>
    /// Every way <paramref name="current"/> differs from the known-good <paramref name="baseline"/>. Any one of them
    /// counts as a game update: a new versionCode, a different libil2cpp.so, a different hash in Config.cfg, or a
    /// changed set of interop assemblies.
    /// </summary>
    public static IReadOnlyList<UpdateSignal> Compare(GameFingerprint baseline, GameFingerprint current)
    {
        var signals = new List<UpdateSignal>();
        if (baseline.VersionCode != current.VersionCode) signals.Add(UpdateSignal.VersionCode);
        if (!HashEquals(baseline.LibIl2CppSha512, current.LibIl2CppSha512)) signals.Add(UpdateSignal.LibIl2CppHash);
        if (!HashEquals(baseline.RecordedAssemblyHash, current.RecordedAssemblyHash)) signals.Add(UpdateSignal.RecordedAssemblyHash);
        if (!SameFiles(baseline.Il2CppAssemblies, current.Il2CppAssemblies)) signals.Add(UpdateSignal.Il2CppAssemblies);
        return signals;
    }

    public static bool HashEquals(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool SameFiles(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && HashEquals(kv.Value, v));
}

public enum Compatibility
{
    /// <summary>The release lists this versionCode and was built for this exact libil2cpp.so.</summary>
    Supported,

    /// <summary>The release does not list this versionCode.</summary>
    UnsupportedVersionCode,

    /// <summary>The versionCode is listed but the game binary is not the one the release was built for.</summary>
    DifferentGameBinary,
}

public static class CompatibilityCheck
{
    public static Compatibility Check(ReleaseManifest release, long versionCode, string libIl2CppSha512)
    {
        if (!release.GameVersionCodes.Contains((int)versionCode)) return Compatibility.UnsupportedVersionCode;
        if (!UpdateDetection.HashEquals(release.Il2CppAssemblyHash, libIl2CppSha512)) return Compatibility.DifferentGameBinary;
        return Compatibility.Supported;
    }
}

/// <summary>Parsers for what the headset's tools print. Kept here so they are tested without a headset.</summary>
public static class DeviceOutput
{
    /// <summary><c>dumpsys package &lt;pkg&gt;</c>: the first versionCode and versionName (null when not installed).</summary>
    public static (long VersionCode, string VersionName)? PackageVersion(string dumpsys)
    {
        var code = Regex.Match(dumpsys, @"versionCode=(\d+)");
        if (!code.Success) return null;
        var name = Regex.Match(dumpsys, @"versionName=(\S+)");
        return (long.Parse(code.Groups[1].Value, CultureInfo.InvariantCulture), name.Success ? name.Groups[1].Value : "");
    }

    /// <summary>
    /// <c>dumpsys package &lt;pkg&gt;</c>: whether the installed build is debuggable. The store build is not; Lime Loader's
    /// patcher marks the patched build debuggable, so this tells them apart without copying the APK.
    /// </summary>
    public static bool IsDebuggable(string dumpsys) =>
        Regex.IsMatch(dumpsys, @"(?m)^\s*(pkgFlags|flags)=\[[^\]]*\bDEBUGGABLE\b");

    /// <summary><c>pm path &lt;pkg&gt;</c>: the APKs, base first.</summary>
    public static List<string> PackagePaths(string pmPath)
    {
        var paths = pmPath.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("package:", StringComparison.Ordinal))
            .Select(l => l["package:".Length..])
            .Where(p => p.EndsWith(".apk", StringComparison.Ordinal))
            .ToList();
        return paths.OrderBy(p => Path.GetFileName(p) == "base.apk" ? 0 : 1).ThenBy(p => p, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// <c>sha256sum</c> / <c>sha512sum</c> output ("hash␠␠path" per line) as path → hash, paths made relative by
    /// stripping <paramref name="stripPrefix"/> (and a leading "./").
    /// </summary>
    public static Dictionary<string, string> HashList(string output, string stripPrefix = "")
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var m = Regex.Match(line, @"^([0-9a-fA-F]{32,128})\s+\*?(.+)$");
            if (!m.Success) continue;
            var path = m.Groups[2].Value;
            if (stripPrefix.Length > 0 && path.StartsWith(stripPrefix, StringComparison.Ordinal)) path = path[stripPrefix.Length..];
            if (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
            path = path.TrimStart('/');
            result[path] = m.Groups[1].Value.ToLowerInvariant();
        }

        return result;
    }

    /// <summary>Lime Loader's Config.cfg ([Il2CppAssemblyGenerator] in TOML): GameAssemblyHash, MetadataId, OldFiles.</summary>
    public static (string GameAssemblyHash, string MetadataId, List<string> OldFiles) GeneratorConfig(string toml)
    {
        string Value(string key)
        {
            var m = Regex.Match(toml, $@"(?m)^\s*{key}\s*=\s*""([^""]*)""");
            return m.Success ? m.Groups[1].Value : "";
        }

        var files = new List<string>();
        var list = Regex.Match(toml, @"(?ms)^\s*OldFiles\s*=\s*\[(.*?)\]");
        if (list.Success)
            files.AddRange(Regex.Matches(list.Groups[1].Value, "\"([^\"]*)\"").Select(m => m.Groups[1].Value));
        return (Value("GameAssemblyHash"), Value("MetadataId"), files);
    }

    /// <summary>True once Latest.log says the interop assemblies are usable; false if it says generation failed.</summary>
    public static bool? LimeReady(string latestLog, GameConfig config)
    {
        if (config.LimeLoader.FailedLogLines.Any(l => latestLog.Contains(l, StringComparison.Ordinal))) return false;
        if (config.LimeLoader.ReadyLogLines.Any(l => latestLog.Contains(l, StringComparison.Ordinal))) return true;
        return null;
    }

    /// <summary><c>cmd package resolve-activity --brief &lt;pkg&gt;</c>: the launcher component ("pkg/.Activity").</summary>
    public static string? LauncherActivity(string output) =>
        output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Contains('/') && !l.StartsWith("priority", StringComparison.Ordinal));
}
