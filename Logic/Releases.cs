using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EmberInstaller.Logic;

/// <summary>A semantic version (MAJOR.MINOR.PATCH with an optional -prerelease), ordered by SemVer precedence.</summary>
public readonly record struct SemVersion(int Major, int Minor, int Patch, string Prerelease) : IComparable<SemVersion>
{
    private static readonly Regex Pattern = new(@"^(\d+)\.(\d+)(?:\.(\d+))?(?:-([0-9A-Za-z.-]+))?$", RegexOptions.CultureInvariant);

    public static bool TryParse(string? text, out SemVersion version)
    {
        version = default;
        if (text == null) return false;
        var m = Pattern.Match(text.Trim());
        if (!m.Success) return false;
        version = new SemVersion(
            int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
            m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : 0,
            m.Groups[4].Success ? m.Groups[4].Value : "");
        return true;
    }

    public static SemVersion Parse(string text) =>
        TryParse(text, out var v) ? v : throw new FormatException($"'{text}' is not a version");

    /// <summary>A GitHub tag as a version: "v0.1.0" (Ember) and "v-1.0.6" (Lime Loader) both work.</summary>
    public static bool TryParseTag(string? tag, out SemVersion version)
    {
        version = default;
        if (tag == null) return false;
        var t = tag.Trim();
        if (t.StartsWith("v-", StringComparison.OrdinalIgnoreCase)) t = t[2..];
        else if (t.StartsWith('v') || t.StartsWith('V')) t = t[1..];
        return TryParse(t, out version);
    }

    public bool IsPrerelease => Prerelease.Length > 0;

    public int CompareTo(SemVersion other)
    {
        int c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        // A version without a prerelease ranks above the same version with one
        if (Prerelease.Length == 0 && other.Prerelease.Length == 0) return 0;
        if (Prerelease.Length == 0) return 1;
        if (other.Prerelease.Length == 0) return -1;
        var a = Prerelease.Split('.');
        var b = other.Prerelease.Split('.');
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            bool an = int.TryParse(a[i], NumberStyles.None, CultureInfo.InvariantCulture, out var ai);
            bool bn = int.TryParse(b[i], NumberStyles.None, CultureInfo.InvariantCulture, out var bi);
            c = an && bn ? ai.CompareTo(bi) : an ? -1 : bn ? 1 : string.CompareOrdinal(a[i], b[i]);
            if (c != 0) return c;
        }

        return a.Length.CompareTo(b.Length);
    }

    public static bool operator <(SemVersion a, SemVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(SemVersion a, SemVersion b) => a.CompareTo(b) > 0;
    public static bool operator <=(SemVersion a, SemVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >=(SemVersion a, SemVersion b) => a.CompareTo(b) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}" + (IsPrerelease ? "-" + Prerelease : "");
}

/// <summary>A release asset's name and SHA-256, as listed in release.json.</summary>
public sealed record AssetHash(string Name, string Sha256);

/// <summary>
/// <c>release.json</c>, exactly as Ember's RELEASES.md defines it. <see cref="Parse"/> rejects anything that does
/// not follow the contract, so the installer never acts on a half-understood release.
/// </summary>
public sealed class ReleaseManifest
{
    public SemVersion ModVersion { get; init; }
    public SemVersion LimeLoaderVersion { get; init; }
    public IReadOnlyList<int> GameVersionCodes { get; init; } = [];

    /// <summary>SHA-512 of the supported game build's libil2cpp.so, uppercase hex.</summary>
    public string Il2CppAssemblyHash { get; init; } = "";

    public IReadOnlyList<AssetHash> Assets { get; init; } = [];

    public string LimeLoaderVersionText { get; init; } = "";
    public string ModVersionText { get; init; } = "";

    private static readonly Regex Sha512Hex = new("^[0-9A-Fa-f]{128}$");
    private static readonly Regex Sha256Hex = new("^[0-9a-f]{64}$");

    public static ReleaseManifest Parse(string json)
    {
        JsonElement root;
        try
        {
            root = JsonDocument.Parse(json).RootElement;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("release.json is not valid JSON: " + ex.Message, ex);
        }

        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("release.json must be an object");

        string Str(string name) =>
            root.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : throw new InvalidDataException($"release.json: {name} is missing");

        var modText = Str("modVersion");
        var limeText = Str("limeLoaderVersion");
        if (!SemVersion.TryParse(modText, out var mod)) throw new InvalidDataException($"release.json: modVersion '{modText}' is not a version");
        if (!SemVersion.TryParse(limeText, out var lime)) throw new InvalidDataException($"release.json: limeLoaderVersion '{limeText}' is not a version");

        if (!root.TryGetProperty("gameVersionCodes", out var codes) || codes.ValueKind != JsonValueKind.Array || codes.GetArrayLength() == 0)
            throw new InvalidDataException("release.json: gameVersionCodes must be a non-empty array");
        var versionCodes = new List<int>();
        foreach (var c in codes.EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.Number || !c.TryGetInt32(out var code) || code <= 0)
                throw new InvalidDataException("release.json: gameVersionCodes must hold positive integers");
            versionCodes.Add(code);
        }

        var hash = Str("il2cppAssemblyHash");
        if (!Sha512Hex.IsMatch(hash)) throw new InvalidDataException("release.json: il2cppAssemblyHash must be 128 hex digits (SHA-512)");

        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("release.json: assets must be an array");
        var list = new List<AssetHash>();
        foreach (var a in assets.EnumerateArray())
        {
            var name = a.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "";
            var sha = a.TryGetProperty("sha256", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()! : "";
            if (name.Length == 0 || name.Contains('/') || name.Contains('\\')) throw new InvalidDataException("release.json: an asset has no valid name");
            if (!Sha256Hex.IsMatch(sha)) throw new InvalidDataException($"release.json: asset {name} needs a lowercase hex sha256");
            if (list.Any(x => x.Name == name)) throw new InvalidDataException($"release.json: asset {name} is listed twice");
            list.Add(new AssetHash(name, sha));
        }

        return new ReleaseManifest
        {
            ModVersion = mod,
            ModVersionText = modText,
            LimeLoaderVersion = lime,
            LimeLoaderVersionText = limeText,
            GameVersionCodes = versionCodes,
            Il2CppAssemblyHash = hash.ToUpperInvariant(),
            Assets = list,
        };
    }

    /// <summary>The asset list must contain the mod and Lime Loader zips this game config expects.</summary>
    public void RequireAssets(GameConfig config)
    {
        foreach (var name in new[] { config.ModAssetName(ModVersionText), config.LoaderAssetName(LimeLoaderVersionText) })
            if (Assets.All(a => a.Name != name))
                throw new InvalidDataException($"release.json does not list {name}");
    }

    public string Sha256Of(string assetName) =>
        Assets.FirstOrDefault(a => a.Name == assetName)?.Sha256 ?? throw new InvalidDataException($"release.json does not list {assetName}");
}

/// <summary>One GitHub release, from the REST API's release objects.</summary>
public sealed class GitHubRelease
{
    public string Tag { get; init; } = "";
    public string Name { get; init; } = "";
    public bool Draft { get; init; }
    public bool Prerelease { get; init; }
    public DateTimeOffset? PublishedAt { get; init; }
    public IReadOnlyList<GitHubAsset> Assets { get; init; } = [];

    public sealed record GitHubAsset(string Name, string DownloadUrl, long Size);

    public GitHubAsset? Asset(string name) => Assets.FirstOrDefault(a => a.Name == name);

    /// <summary>Parses GET /repos/{owner}/{repo}/releases (an array) or a single release object.</summary>
    public static List<GitHubRelease> ParseList(string json)
    {
        var root = JsonDocument.Parse(json).RootElement;
        var items = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToList() : [root];
        var result = new List<GitHubRelease>();
        foreach (var r in items)
        {
            var assets = new List<GitHubAsset>();
            if (r.TryGetProperty("assets", out var a) && a.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in a.EnumerateArray())
                {
                    assets.Add(new GitHubAsset(
                        asset.GetProperty("name").GetString() ?? "",
                        asset.GetProperty("browser_download_url").GetString() ?? "",
                        asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var s) ? s : 0));
                }
            }

            result.Add(new GitHubRelease
            {
                Tag = r.GetProperty("tag_name").GetString() ?? "",
                Name = r.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                Draft = r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True,
                Prerelease = r.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True,
                PublishedAt = r.TryGetProperty("published_at", out var at) && at.ValueKind == JsonValueKind.String &&
                              DateTimeOffset.TryParse(at.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
                    ? t
                    : null,
                Assets = assets,
            });
        }

        return result;
    }

    /// <summary>
    /// The newest usable release: never a draft, a pre-release only when asked for, highest tag version first.
    /// Releases whose tag is not a version are ignored.
    /// </summary>
    public static GitHubRelease? Latest(IEnumerable<GitHubRelease> releases, bool includePrereleases)
    {
        return releases
            .Where(r => !r.Draft && (includePrereleases || !r.Prerelease))
            .Select(r => (Release: r, Ok: SemVersion.TryParseTag(r.Tag, out var v), Version: v))
            .Where(x => x.Ok && (includePrereleases || !x.Version.IsPrerelease))
            .OrderByDescending(x => x.Version)
            .Select(x => x.Release)
            .FirstOrDefault();
    }
}
