using System.Net.Http.Headers;
using System.Security.Cryptography;
using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>The mod's GitHub releases (see the release contract in Ember's RELEASES.md).</summary>
public static class ReleaseService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("EmberInstaller", AppInfo.Current.VersionString));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public sealed record Release(GitHubRelease GitHub, ReleaseManifest Manifest, string ManifestJson);

    /// <summary>The newest non-draft release (pre-releases only when enabled in settings), with its release.json.</summary>
    public static async Task<Release> LatestAsync(CancellationToken token = default)
    {
        var config = Game.Config;
        var url = $"https://api.github.com/repos/{config.Releases.Owner}/{config.Releases.Repository}/releases?per_page=30";
        var releases = GitHubRelease.ParseList(await Http.GetStringAsync(url, token));
        var latest = GitHubRelease.Latest(releases, Settings.IncludePrereleases)
                     ?? throw new InvalidOperationException($"{config.Releases.Owner}/{config.Releases.Repository} has no releases yet");

        var manifestAsset = latest.Asset(config.Releases.ManifestAsset)
                            ?? throw new InvalidDataException($"Release {latest.Tag} has no {config.Releases.ManifestAsset}");
        var manifestJson = await Http.GetStringAsync(manifestAsset.DownloadUrl, token);
        var manifest = ReleaseManifest.Parse(manifestJson);
        manifest.RequireAssets(config);
        if (!SemVersion.TryParseTag(latest.Tag, out var tagVersion) || tagVersion != manifest.ModVersion)
            throw new InvalidDataException($"Release {latest.Tag} says it is {manifest.ModVersionText}");
        foreach (var asset in manifest.Assets)
            if (latest.Asset(asset.Name) == null)
                throw new InvalidDataException($"Release {latest.Tag} lists {asset.Name} but does not have it");

        AppLog.Write($"Latest release: {latest.Tag} (Lime Loader {manifest.LimeLoaderVersionText}, game versionCodes {string.Join(", ", manifest.GameVersionCodes)})");
        return new Release(latest, manifest, manifestJson);
    }

    /// <summary>Downloads (or reuses from the cache) an asset and checks its SHA-256 against release.json.</summary>
    public static async Task<string> DownloadAsync(Release release, string assetName, Action<string> progress, CancellationToken token)
    {
        var expected = release.Manifest.Sha256Of(assetName);
        var dir = Path.Combine(FileSystem.CacheDirectory, "downloads");
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, assetName);
        if (File.Exists(target) && await Sha256Async(target) == expected)
        {
            AppLog.Write($"Using the cached {assetName}");
            return target;
        }

        var asset = release.GitHub.Asset(assetName) ?? throw new InvalidDataException($"Release {release.GitHub.Tag} has no {assetName}");
        progress($"Downloading {assetName}...");
        var temp = target + ".part";
        using (var response = await Http.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token))
        {
            response.EnsureSuccessStatusCode();
            await using var output = File.Create(temp);
            await using var input = await response.Content.ReadAsStreamAsync(token);
            var buffer = new byte[1 << 16];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, token)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), token);
                done += read;
                if (asset.Size > 0) progress($"Downloading {assetName}... {done * 100 / asset.Size}%");
            }
        }

        var actual = await Sha256Async(temp);
        if (actual != expected)
        {
            File.Delete(temp);
            throw new InvalidDataException($"{assetName} does not match release.json (sha256 {actual}, expected {expected})");
        }

        File.Move(temp, target, overwrite: true);
        AppLog.Write($"Downloaded and verified {assetName}");
        return target;
    }

    public static async Task<string> Sha256Async(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
    }
}
