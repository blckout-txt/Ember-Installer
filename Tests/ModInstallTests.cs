using EmberInstaller.Logic;

namespace EmberInstaller.Tests;

public class ModInstallTests
{
    private static readonly GameConfig Config = TestConfig.Load();
    private const string Base = "/sdcard/MelonLoader/de.erthu.ancientdungeonfull";

    [Fact]
    public void ZipEntriesMapUnderLimeLoadersFolder()
    {
        var plan = ModZipLayout.Map(
        [
            "Mods/", "Mods/Ember.dll",
            "MelonLoader/Il2CppAssemblies/Assembly-CSharp.dll",
            "MelonLoader/Dependencies/Il2CppAssemblyGenerator/Config.cfg",
            "README.txt",
        ], Config);

        Assert.Equal(
        [
            $"{Base}/Mods/Ember.dll",
            $"{Base}/MelonLoader/Il2CppAssemblies/Assembly-CSharp.dll",
            $"{Base}/MelonLoader/Dependencies/Il2CppAssemblyGenerator/Config.cfg",
        ], plan.Files.Select(f => f.DevicePath));
        Assert.Equal(["README.txt"], plan.Ignored);
        Assert.True(plan.HasInteropAssemblies(Config));
    }

    [Theory]
    [InlineData("Mods/../../evil.dll")]
    [InlineData("/Mods/Ember.dll")]
    [InlineData("Mods//Ember.dll")]
    [InlineData("C:/Mods/Ember.dll")]
    public void UnsafePathsRejectTheZip(string entry) =>
        Assert.Throws<InvalidDataException>(() => ModZipLayout.Map(["Mods/Ember.dll", entry], Config));

    [Fact]
    public void AZipWithoutModsIsRejected() =>
        Assert.Throws<InvalidDataException>(() => ModZipLayout.Map(["UserData/x.cfg"], Config));

    [Fact]
    public void InteropAssembliesNeedTheirConfig() =>
        Assert.Throws<InvalidDataException>(() => ModZipLayout.Map(["Mods/Ember.dll", "MelonLoader/Il2CppAssemblies/A.dll"], Config));

    [Fact]
    public void BackslashEntriesAreNormalised() =>
        Assert.Equal($"{Base}/Mods/Ember.dll", ModZipLayout.Map(["Mods\\Ember.dll"], Config).Files.Single().DevicePath);

    [Fact]
    public void UpdatesRemoveOnlyFilesTheNewReleaseDropped()
    {
        var previous = new InstallManifest
        {
            Files = [new("Mods/Ember.dll", "a", 1), new("Mods/Old.dll", "b", 1), new("MelonLoader/Il2CppAssemblies/X.dll", "c", 1)],
        };
        Assert.Equal(["Mods/Old.dll"], InstallManifest.Removed(previous, ["Mods/Ember.dll", "MelonLoader/Il2CppAssemblies/X.dll"]));
        Assert.Empty(InstallManifest.Removed(null, ["Mods/Ember.dll"]));
    }

    [Fact]
    public void ManifestVerificationNamesMissingAndChangedFiles()
    {
        var manifest = new InstallManifest { Files = [new("Mods/Ember.dll", "AA", 1), new("Mods/B.dll", "bb", 1)] };
        var problems = manifest.Problems(new Dictionary<string, string> { ["Mods/Ember.dll"] = "aa" });
        Assert.Equal(["missing: Mods/B.dll"], problems);
        problems = manifest.Problems(new Dictionary<string, string> { ["Mods/Ember.dll"] = "ff", ["Mods/B.dll"] = "bb" });
        Assert.Equal(["changed: Mods/Ember.dll"], problems);
    }

    [Fact]
    public void ManifestRoundTrips()
    {
        var m = new InstallManifest { ModVersion = "0.1.0", Files = [new("Mods/Ember.dll", "ab", 3)] };
        var back = InstallManifest.Deserialize(m.Serialize())!;
        Assert.Equal("0.1.0", back.ModVersion);
        Assert.Equal(m.Files, back.Files);
    }

    [Fact]
    public void CacheKeysDependOnGameBuildLoaderAndKey()
    {
        var key = PatchCache.Key("de.erthu.ancientdungeonfull", 326, "1.0.6", "ab12");
        Assert.Equal("de.erthu.ancientdungeonfull-vc326-lime1.0.6-keyab12", key);
        Assert.NotEqual(key, PatchCache.Key("de.erthu.ancientdungeonfull", 327, "1.0.6", "ab12"));
        Assert.NotEqual(key, PatchCache.Key("de.erthu.ancientdungeonfull", 326, "1.0.7", "ab12"));
        Assert.Throws<ArgumentOutOfRangeException>(() => PatchCache.Key("p.q", 0, "1.0.6", "k"));
    }

    [Fact]
    public void ANewLoaderOrKeyMakesOldCacheEntriesStale()
    {
        var keys = new[]
        {
            PatchCache.Key("p.q", 326, "1.0.5", "k1"),
            PatchCache.Key("p.q", 326, "1.0.6", "k1"),
            PatchCache.Key("p.q", 327, "1.0.6", "k1"),
            PatchCache.Key("p.q", 327, "1.0.6", "k2"),
            "junk",
        };
        Assert.Equal([keys[0], keys[3], "junk"], PatchCache.Stale(keys, "p.q", "1.0.6", "k1").ToArray());
    }

    private static string Q(string p) => DevicePath.Quote(p);

    [Fact]
    public void StagedInstallSwapsTheInteropFolderWholeAndMovesOtherFiles()
    {
        var plan = ModZipLayout.Map(
        [
            "Mods/Ember.dll",
            "MelonLoader/Il2CppAssemblies/Assembly-CSharp.dll",
            "MelonLoader/Il2CppAssemblies/Il2CppADVR.dll",
            "MelonLoader/Dependencies/Il2CppAssemblyGenerator/Config.cfg",
        ], Config);
        var command = StagedInstall.MoveCommand(plan.Files, ["Mods/Old.dll", "MelonLoader/Il2CppAssemblies/Gone.dll"], "/sdcard/EmberInstaller/staging", Config);
        var steps = command.Split("; ");

        Assert.Equal("set -e", steps[0]);
        // The interop set is replaced as a folder: no per-file moves or removals inside it
        Assert.Contains($"rm -rf {Q($"{Base}/MelonLoader/Il2CppAssemblies")}", steps);
        Assert.Contains($"mv {Q("/sdcard/EmberInstaller/staging/MelonLoader/Il2CppAssemblies")} {Q($"{Base}/MelonLoader/Il2CppAssemblies")}", steps);
        Assert.DoesNotContain(steps, s => s.Contains("Assembly-CSharp.dll") || s.Contains("Gone.dll"));
        // Other files are moved individually, so other mods in Mods/ stay
        Assert.Contains($"mv -f {Q("/sdcard/EmberInstaller/staging/Mods/Ember.dll")} {Q($"{Base}/Mods/Ember.dll")}", steps);
        Assert.Contains($"mv -f {Q("/sdcard/EmberInstaller/staging/MelonLoader/Dependencies/Il2CppAssemblyGenerator/Config.cfg")} {Q($"{Base}/MelonLoader/Dependencies/Il2CppAssemblyGenerator/Config.cfg")}", steps);
        Assert.DoesNotContain(steps, s => s.StartsWith("rm -rf") && s.Contains("/Mods"));
        Assert.Contains($"rm -f {Q($"{Base}/Mods/Old.dll")}", steps);
        Assert.Equal($"rm -rf {Q("/sdcard/EmberInstaller/staging")}", steps[^1]);
    }

    [Fact]
    public void StagedInstallWithoutInteropLeavesTheInteropFolderAlone()
    {
        var plan = ModZipLayout.Map(["Mods/Ember.dll"], Config);
        var command = StagedInstall.MoveCommand(plan.Files, [], "/sdcard/EmberInstaller/staging", Config);
        Assert.DoesNotContain("Il2CppAssemblies", command);
        Assert.Contains($"mv -f {Q("/sdcard/EmberInstaller/staging/Mods/Ember.dll")} {Q($"{Base}/Mods/Ember.dll")}", command);
    }
}
