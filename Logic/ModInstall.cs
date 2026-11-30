using System.Text.Json;

namespace EmberInstaller.Logic;

/// <summary>Where one file from a mod zip goes on the headset.</summary>
/// <param name="EntryName">The zip entry, '/'-separated.</param>
/// <param name="RelativePath">The same path relative to Lime Loader's base directory.</param>
/// <param name="DevicePath">Absolute path on the headset.</param>
public sealed record InstallTarget(string EntryName, string RelativePath, string DevicePath);

/// <summary>
/// Maps a mod zip onto Lime Loader's folder. Per the release contract the zip mirrors that folder, but only these
/// parts of it are ever written: <c>Mods/</c>, <c>MelonLoader/Il2CppAssemblies/</c> and the assembly generator's
/// <c>Config.cfg</c> (shipped with the assemblies). Anything else is reported and left alone, and a path that would
/// escape the folder rejects the whole zip.
/// </summary>
public static class ModZipLayout
{
    public sealed record Plan(IReadOnlyList<InstallTarget> Files, IReadOnlyList<string> Ignored)
    {
        public bool HasInteropAssemblies(GameConfig config) =>
            Files.Any(f => f.RelativePath.StartsWith(config.LimeLoader.Il2CppAssembliesDirectory + "/", StringComparison.Ordinal));

        public bool HasGeneratorConfig(GameConfig config) =>
            Files.Any(f => f.RelativePath == config.LimeLoader.GeneratorConfigFile);
    }

    public static Plan Map(IEnumerable<string> entryNames, GameConfig config)
    {
        var lime = config.LimeLoader;
        var files = new List<InstallTarget>();
        var ignored = new List<string>();
        foreach (var raw in entryNames)
        {
            var entry = raw.Replace('\\', '/');
            if (entry.EndsWith('/')) continue; // directory entries carry nothing

            var parts = entry.Split('/');
            if (entry.StartsWith('/') || parts.Any(p => p is ".." or "." or "") || entry.Contains(':'))
                throw new InvalidDataException($"The mod zip contains an unsafe path: {raw}");

            bool allowed = entry.StartsWith(lime.ModsDirectory + "/", StringComparison.Ordinal)
                           || entry.StartsWith(lime.Il2CppAssembliesDirectory + "/", StringComparison.Ordinal)
                           || entry == lime.GeneratorConfigFile;
            if (!allowed)
            {
                ignored.Add(entry);
                continue;
            }

            files.Add(new InstallTarget(entry, entry, DevicePath.Combine(config.LimeBase, entry)));
        }

        if (files.Count != files.Select(f => f.RelativePath).Distinct(StringComparer.Ordinal).Count())
            throw new InvalidDataException("The mod zip lists the same file twice");
        if (!files.Any(f => f.RelativePath.StartsWith(lime.ModsDirectory + "/", StringComparison.Ordinal)))
            throw new InvalidDataException($"The mod zip has nothing under {lime.ModsDirectory}/");

        // Il2CppAssemblies and Config.cfg go together: Lime Loader trusts the assemblies only through Config.cfg
        var plan = new Plan(files, ignored);
        if (plan.HasInteropAssemblies(config) != plan.HasGeneratorConfig(config))
            throw new InvalidDataException("The mod zip ships Il2CppAssemblies without Config.cfg (or the other way round)");
        return plan;
    }
}

/// <summary>A file the installer put on the headset.</summary>
public sealed record InstalledFile(string RelativePath, string Sha256, long Size);

/// <summary>
/// What the installer last installed, so an update replaces exactly those files and removes the ones the new
/// release no longer has, and an uninstall removes only what the installer added.
/// </summary>
public sealed class InstallManifest
{
    public string ModVersion { get; init; } = "";
    public string LimeLoaderVersion { get; init; } = "";
    public DateTimeOffset InstalledAt { get; init; }
    public List<InstalledFile> Files { get; init; } = [];

    /// <summary>Files from <paramref name="previous"/> that <paramref name="next"/> does not have: delete these.</summary>
    public static IReadOnlyList<string> Removed(InstallManifest? previous, IEnumerable<string> nextRelativePaths)
    {
        if (previous == null) return [];
        var keep = new HashSet<string>(nextRelativePaths, StringComparer.Ordinal);
        return previous.Files.Select(f => f.RelativePath).Where(p => !keep.Contains(p)).ToList();
    }

    /// <summary>Compares what is on the headset (relative path → sha256) with the manifest.</summary>
    public IReadOnlyList<string> Problems(IReadOnlyDictionary<string, string> onDevice)
    {
        var problems = new List<string>();
        foreach (var f in Files)
        {
            if (!onDevice.TryGetValue(f.RelativePath, out var sha)) problems.Add($"missing: {f.RelativePath}");
            else if (!string.Equals(sha, f.Sha256, StringComparison.OrdinalIgnoreCase)) problems.Add($"changed: {f.RelativePath}");
        }

        return problems;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    public static InstallManifest? Deserialize(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<InstallManifest>(json, Json);
}

/// <summary>
/// The patched-APK cache. A patched build depends on the game build (versionCode), the Lime Loader version it was
/// patched with, and the signing key; anything else (a new mod release) does not need re-patching.
/// </summary>
public static class PatchCache
{
    public static string Key(string packageName, long versionCode, string limeLoaderVersion, string signingKeyId)
    {
        static string Clean(string s) => new(s.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray());
        if (versionCode <= 0) throw new ArgumentOutOfRangeException(nameof(versionCode));
        if (string.IsNullOrWhiteSpace(limeLoaderVersion)) throw new ArgumentException("Lime Loader version is required", nameof(limeLoaderVersion));
        if (string.IsNullOrWhiteSpace(signingKeyId)) throw new ArgumentException("signing key id is required", nameof(signingKeyId));
        return $"{Clean(packageName)}-vc{versionCode}-lime{Clean(limeLoaderVersion)}-key{Clean(signingKeyId)}";
    }

    /// <summary>Cache entries made with anything other than the current Lime Loader version or key: delete them.</summary>
    public static IEnumerable<string> Stale(IEnumerable<string> keys, string packageName, string limeLoaderVersion, string signingKeyId)
    {
        foreach (var key in keys)
        {
            var parts = key.Split("-vc");
            if (parts.Length != 2) { yield return key; continue; }
            var tail = parts[1];
            bool current = key.StartsWith(packageName + "-vc", StringComparison.Ordinal)
                           && tail.Contains("-lime" + limeLoaderVersion + "-", StringComparison.Ordinal)
                           && tail.EndsWith("-key" + signingKeyId, StringComparison.Ordinal);
            if (!current) yield return key;
        }
    }
}
