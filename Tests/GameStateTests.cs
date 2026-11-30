using EmberInstaller.Logic;

namespace EmberInstaller.Tests;

public class GameStateTests
{
    private static GameFingerprint Baseline() => new()
    {
        VersionCode = 326,
        LibIl2CppSha512 = "ABCD",
        RecordedAssemblyHash = "ABCD",
        Il2CppAssemblies = new() { ["A.dll"] = "11", ["B.dll"] = "22" },
    };

    [Fact]
    public void NothingChangedMeansNoUpdate() => Assert.Empty(UpdateDetection.Compare(Baseline(), Baseline()));

    [Fact]
    public void HashCaseDoesNotMatter()
    {
        var current = Baseline();
        var lower = new GameFingerprint { VersionCode = 326, LibIl2CppSha512 = "abcd", RecordedAssemblyHash = "abcd", Il2CppAssemblies = current.Il2CppAssemblies };
        Assert.Empty(UpdateDetection.Compare(current, lower));
    }

    [Fact]
    public void EachSignalAloneCountsAsAnUpdate()
    {
        var b = Baseline();
        Assert.Equal([UpdateSignal.VersionCode], UpdateDetection.Compare(b, new GameFingerprint { VersionCode = 327, LibIl2CppSha512 = "ABCD", RecordedAssemblyHash = "ABCD", Il2CppAssemblies = b.Il2CppAssemblies }));
        Assert.Equal([UpdateSignal.LibIl2CppHash], UpdateDetection.Compare(b, new GameFingerprint { VersionCode = 326, LibIl2CppSha512 = "EEEE", RecordedAssemblyHash = "ABCD", Il2CppAssemblies = b.Il2CppAssemblies }));
        Assert.Equal([UpdateSignal.RecordedAssemblyHash], UpdateDetection.Compare(b, new GameFingerprint { VersionCode = 326, LibIl2CppSha512 = "ABCD", RecordedAssemblyHash = "", Il2CppAssemblies = b.Il2CppAssemblies }));
        Assert.Equal([UpdateSignal.Il2CppAssemblies], UpdateDetection.Compare(b, new GameFingerprint { VersionCode = 326, LibIl2CppSha512 = "ABCD", RecordedAssemblyHash = "ABCD", Il2CppAssemblies = new() { ["A.dll"] = "11" } }));
        Assert.Equal([UpdateSignal.Il2CppAssemblies], UpdateDetection.Compare(b, new GameFingerprint { VersionCode = 326, LibIl2CppSha512 = "ABCD", RecordedAssemblyHash = "ABCD", Il2CppAssemblies = new() { ["A.dll"] = "11", ["B.dll"] = "99" } }));
    }

    [Fact]
    public void FingerprintRoundTrips()
    {
        var back = GameFingerprint.Deserialize(Baseline().Serialize())!;
        Assert.Empty(UpdateDetection.Compare(Baseline(), back));
    }

    [Fact]
    public void CompatibilityNeedsTheVersionCodeAndTheExactBinary()
    {
        var release = ReleaseManifest.Parse(ReleaseTests.ManifestJson(codes: "[326, 327]"));
        var hash = release.Il2CppAssemblyHash;
        Assert.Equal(Compatibility.Supported, CompatibilityCheck.Check(release, 326, hash.ToLowerInvariant()));
        Assert.Equal(Compatibility.UnsupportedVersionCode, CompatibilityCheck.Check(release, 400, hash));
        Assert.Equal(Compatibility.DifferentGameBinary, CompatibilityCheck.Check(release, 327, new string('0', 128)));
    }

    [Fact]
    public void DumpsysVersionIsRead()
    {
        const string dumpsys = "Packages:\n  Package [de.erthu.ancientdungeonfull] (1a2b):\n    versionCode=326 minSdk=29 targetSdk=34\n    versionName=ea0.1.10.2\n";
        Assert.Equal((326L, "ea0.1.10.2"), DeviceOutput.PackageVersion(dumpsys));
        Assert.Null(DeviceOutput.PackageVersion("Unable to find package"));
    }

    [Fact]
    public void PatchedBuildsAreRecognisedByTheirDebuggableFlag()
    {
        Assert.True(DeviceOutput.IsDebuggable("    flags=[ DEBUGGABLE HAS_CODE ALLOW_CLEAR_USER_DATA ]\n"));
        Assert.True(DeviceOutput.IsDebuggable("    pkgFlags=[ HAS_CODE DEBUGGABLE ]\n"));
        Assert.False(DeviceOutput.IsDebuggable("    flags=[ HAS_CODE ALLOW_CLEAR_USER_DATA ]\n    privateFlags=[ DEBUGGABLE_X ]\n"));
    }

    [Fact]
    public void PmPathPutsBaseFirst()
    {
        const string output = "package:/data/app/~~x==/de.erthu-y==/split_config.arm64_v8a.apk\npackage:/data/app/~~x==/de.erthu-y==/base.apk\n";
        var paths = DeviceOutput.PackagePaths(output);
        Assert.Equal("/data/app/~~x==/de.erthu-y==/base.apk", paths[0]);
        Assert.Equal(2, paths.Count);
    }

    [Fact]
    public void HashListsBecomeRelativePaths()
    {
        const string output = "aaaa1111aaaa1111aaaa1111aaaa1111  ./files/save.es3\nBBBB2222BBBB2222BBBB2222BBBB2222  /sdcard/x/obb/main.obb\nnot a hash line\n";
        var hashes = DeviceOutput.HashList(output, "/sdcard/x/");
        Assert.Equal("aaaa1111aaaa1111aaaa1111aaaa1111", hashes["files/save.es3"]);
        Assert.Equal("bbbb2222bbbb2222bbbb2222bbbb2222", hashes["obb/main.obb"]);
        Assert.Equal(2, hashes.Count);
    }

    [Fact]
    public void GeneratorConfigIsRead()
    {
        const string cfg = """
            [Il2CppAssemblyGenerator]
            GameAssemblyHash = "A827CA392888"
            MetadataId = "23846144-21E61CEB"
            UnityVersion = "6000.2.13"
            OldFiles = [ "Assembly-CSharp.dll", "Il2Cppmscorlib.dll" ]
            """;
        var (hash, metadata, files) = DeviceOutput.GeneratorConfig(cfg);
        Assert.Equal("A827CA392888", hash);
        Assert.Equal("23846144-21E61CEB", metadata);
        Assert.Equal(["Assembly-CSharp.dll", "Il2Cppmscorlib.dll"], files);
        Assert.Equal("", DeviceOutput.GeneratorConfig("").GameAssemblyHash);
    }

    [Fact]
    public void LatestLogSaysWhenLimeLoaderIsReady()
    {
        var config = TestConfig.Load();
        Assert.True(DeviceOutput.LimeReady("[12:00] [Il2CppAssemblyGenerator] Interop assemblies are up to date.", config));
        Assert.True(DeviceOutput.LimeReady("Interop assemblies are ready. Restart the game to load mods.", config));
        Assert.False(DeviceOutput.LimeReady("Assembly generation failed. The next launch will retry.", config));
        Assert.Null(DeviceOutput.LimeReady("Preparing interop assemblies on this device.", config));
    }

    [Fact]
    public void LauncherActivityIsTheComponentLine() =>
        Assert.Equal("de.erthu.ancientdungeonfull/com.unity3d.player.UnityPlayerGameActivity",
            DeviceOutput.LauncherActivity("priority=0 preferredOrder=0 match=0x108000 specificIndex=-1 isDefault=false\nde.erthu.ancientdungeonfull/com.unity3d.player.UnityPlayerGameActivity\n"));
}
