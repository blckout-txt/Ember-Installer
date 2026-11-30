using EmberInstaller.Logic;

namespace EmberInstaller.Tests;

public class ReleaseTests
{
    private const string Hash512 = "A82797B2C0FFEE00A82797B2C0FFEE00A82797B2C0FFEE00A82797B2C0FFEE00A82797B2C0FFEE00A82797B2C0FFEE00A82797B2C0FFEE00A82797B2CA392888";
    private static readonly string Sha = new('a', 64);

    public static string ManifestJson(string mod = "0.1.0", string lime = "1.0.6", string codes = "[326]", string hash = Hash512, string? assets = null) => $$"""
        {
          "modVersion": "{{mod}}",
          "limeLoaderVersion": "{{lime}}",
          "gameVersionCodes": {{codes}},
          "il2cppAssemblyHash": "{{hash}}",
          "assets": {{assets ?? $$"""[ { "name": "Ember-{{mod}}-quest.zip", "sha256": "{{Sha}}" }, { "name": "limeloader-{{lime}}-quest.zip", "sha256": "{{Sha}}" } ]"""}}
        }
        """;

    [Theory]
    [InlineData("1.2.3", "1.2.4", -1)]
    [InlineData("1.10.0", "1.9.9", 1)]
    [InlineData("1.0.0-beta", "1.0.0", -1)]
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1", -1)]
    [InlineData("1.0.0-alpha.2", "1.0.0-alpha.10", -1)]
    [InlineData("1.0.0-rc.1", "1.0.0-beta.9", 1)]
    [InlineData("2.0", "2.0.0", 0)]
    public void VersionsOrderBySemVer(string a, string b, int expected) =>
        Assert.Equal(expected, Math.Sign(SemVersion.Parse(a).CompareTo(SemVersion.Parse(b))));

    [Theory]
    [InlineData("v0.1.0", "0.1.0")]
    [InlineData("v-1.0.6", "1.0.6")]
    [InlineData("V2.3.4-rc.1", "2.3.4-rc.1")]
    public void TagsParseForBothRepositories(string tag, string expected)
    {
        Assert.True(SemVersion.TryParseTag(tag, out var v));
        Assert.Equal(expected, v.ToString());
    }

    [Fact]
    public void NonVersionTagsAreRejected() => Assert.False(SemVersion.TryParseTag("tv-latest", out _));

    [Fact]
    public void ReleaseJsonParsesPerContract()
    {
        var m = ReleaseManifest.Parse(ManifestJson());
        Assert.Equal("0.1.0", m.ModVersion.ToString());
        Assert.Equal("1.0.6", m.LimeLoaderVersionText);
        Assert.Equal([326], m.GameVersionCodes);
        Assert.Equal(Hash512.ToUpperInvariant(), m.Il2CppAssemblyHash);
        Assert.Equal(Sha, m.Sha256Of("Ember-0.1.0-quest.zip"));
    }

    [Theory]
    [InlineData("mod", "zero")]
    [InlineData("codes", "[]")]
    [InlineData("codes", "[\"326\"]")]
    [InlineData("hash", "ABC")]
    [InlineData("assets", "[ { \"name\": \"x.zip\", \"sha256\": \"NOTHEX\" } ]")]
    [InlineData("assets", "[ { \"name\": \"../x.zip\", \"sha256\": \"" + "0000000000000000000000000000000000000000000000000000000000000000" + "\" } ]")]
    public void InvalidReleaseJsonIsRejected(string field, string value)
    {
        var json = field switch
        {
            "mod" => ManifestJson(mod: value),
            "codes" => ManifestJson(codes: value),
            "hash" => ManifestJson(hash: value),
            _ => ManifestJson(assets: value),
        };
        Assert.Throws<InvalidDataException>(() => ReleaseManifest.Parse(json));
    }

    [Fact]
    public void ReleaseMustListTheConfiguredAssets()
    {
        var config = TestConfig.Load();
        ReleaseManifest.Parse(ManifestJson()).RequireAssets(config);
        var missing = ReleaseManifest.Parse(ManifestJson(assets: $$"""[ { "name": "Ember-0.1.0-quest.zip", "sha256": "{{Sha}}" } ]"""));
        Assert.Throws<InvalidDataException>(() => missing.RequireAssets(config));
    }

    [Fact]
    public void LatestSkipsDraftsAndPrereleasesUnlessAsked()
    {
        var json = """
            [
              { "tag_name": "v0.3.0-beta.1", "prerelease": true, "draft": false, "assets": [] },
              { "tag_name": "v0.4.0", "prerelease": false, "draft": true, "assets": [] },
              { "tag_name": "v0.2.0", "prerelease": false, "draft": false, "assets": [ { "name": "release.json", "browser_download_url": "https://x/release.json", "size": 5 } ] },
              { "tag_name": "v0.10.0-rc", "prerelease": false, "draft": false, "assets": [] },
              { "tag_name": "nightly", "prerelease": false, "draft": false, "assets": [] }
            ]
            """;
        var releases = GitHubRelease.ParseList(json);
        Assert.Equal("v0.2.0", GitHubRelease.Latest(releases, includePrereleases: false)!.Tag);
        Assert.Equal("v0.10.0-rc", GitHubRelease.Latest(releases, includePrereleases: true)!.Tag);
        Assert.Equal("https://x/release.json", releases[2].Asset("release.json")!.DownloadUrl);
    }
}

internal static class TestConfig
{
    public static GameConfig Load() => GameConfig.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "gameconfig.json")));
}
