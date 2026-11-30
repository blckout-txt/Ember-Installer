using EmberInstaller.Logic;

namespace EmberInstaller.Tests;

public class GameConfigTests
{
    private static GameConfig Shipped() => GameConfig.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "gameconfig.json")));

    [Fact]
    public void ShippedConfigIsValid()
    {
        var config = Shipped();
        Assert.Equal("de.erthu.ancientdungeonfull", config.PackageName);
        Assert.Equal("5138511912885491", config.Store.ItemId);
    }

    [Fact]
    public void LimeLoaderPathsResolveFromTheBase()
    {
        var config = Shipped();
        Assert.Equal("/sdcard/MelonLoader/de.erthu.ancientdungeonfull", config.LimeBase);
        Assert.Equal("/sdcard/MelonLoader/de.erthu.ancientdungeonfull/Mods", config.ModsPath);
        Assert.Equal("/sdcard/MelonLoader/de.erthu.ancientdungeonfull/MelonLoader/Il2CppAssemblies", config.Il2CppAssembliesPath);
        Assert.Equal("/sdcard/MelonLoader/de.erthu.ancientdungeonfull/MelonLoader/Dependencies/Il2CppAssemblyGenerator/Config.cfg", config.GeneratorConfigPath);
        Assert.Equal("/sdcard/MelonLoader/de.erthu.ancientdungeonfull/MelonLoader/Latest.log", config.LatestLogPath);
        Assert.Equal("/sdcard/Android/data/de.erthu.ancientdungeonfull", config.DataPath);
    }

    [Fact]
    public void AssetNamesFollowTheReleaseContract()
    {
        var config = Shipped();
        Assert.Equal("Ember-0.1.0-quest.zip", config.ModAssetName("0.1.0"));
        Assert.Equal("limeloader-1.0.6-quest.zip", config.LoaderAssetName("1.0.6"));
        Assert.Equal("release.json", config.Releases.ManifestAsset);
    }

    [Fact]
    public void RetargetingOnlyNeedsTheConfig()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "gameconfig.json"))
            .Replace("de.erthu.ancientdungeonfull", "com.example.othergame");
        var config = GameConfig.Parse(json);
        Assert.Equal("/sdcard/MelonLoader/com.example.othergame/Mods", config.ModsPath);
        Assert.Equal("/sdcard/Android/data/com.example.othergame", config.DataPath);
    }

    [Theory]
    [InlineData("\"packageName\": \"de.erthu.ancientdungeonfull\"", "\"packageName\": \"not a package\"", "packageName")]
    [InlineData("\"itemId\": \"5138511912885491\"", "\"itemId\": \"abc\"", "store.itemId")]
    [InlineData("\"modsDirectory\": \"Mods\"", "\"modsDirectory\": \"../Mods\"", "limeLoader.modsDirectory")]
    [InlineData("\"baseDirectory\": \"/sdcard/MelonLoader/{package}\"", "\"baseDirectory\": \"/data/local/{package}\"", "limeLoader.baseDirectory")]
    [InlineData("\"gameName\": \"Ancient Dungeon VR\",", "\"gameName\": \"Ancient Dungeon VR\", \"typo\": 1,", "typo")]
    public void BadConfigIsRejectedWithItsName(string from, string to, string expected)
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "gameconfig.json")).Replace(from, to);
        var ex = Assert.Throws<InvalidDataException>(() => GameConfig.Parse(json));
        Assert.Contains(expected, ex.Message);
    }

    [Theory]
    [InlineData(new[] { "/sdcard/a", "b", "c/" }, "/sdcard/a/b/c")]
    [InlineData(new[] { "/sdcard/a/", "/abs" }, "/abs")]
    [InlineData(new[] { "/sdcard", "x\\y" }, "/sdcard/x/y")]
    public void DevicePathsUseForwardSlashes(string[] parts, string expected) => Assert.Equal(expected, DevicePath.Combine(parts));

    [Fact]
    public void ShellQuotingSurvivesQuotes() => Assert.Equal("'it'\\''s'", DevicePath.Quote("it's"));
}
