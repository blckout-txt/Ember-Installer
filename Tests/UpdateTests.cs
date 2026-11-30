using EmberInstaller.Logic;

namespace EmberInstaller.Tests;

public class UpdateTests
{
    private static readonly ReleaseManifest Latest = ReleaseManifest.Parse(ReleaseTests.ManifestJson(mod: "0.2.0", lime: "1.0.6", codes: "[326]"));
    private static string Hash => Latest.Il2CppAssemblyHash;

    [Fact]
    public void SameVersionsAreUpToDate() =>
        Assert.Equal(UpdateKind.UpToDate, UpdatePlanner.Plan("0.2.0", "1.0.6", Latest, 326, Hash));

    [Fact]
    public void ANewerModForTheSameLoaderOnlyReinstallsTheMod() =>
        Assert.Equal(UpdateKind.ModOnly, UpdatePlanner.Plan("0.1.0", "1.0.6", Latest, 326, Hash));

    [Fact]
    public void ANewLoaderMeansRepatching() =>
        Assert.Equal(UpdateKind.LoaderAndMod, UpdatePlanner.Plan("0.1.0", "1.0.5", Latest, 326, Hash));

    [Fact]
    public void ANewerInstalledModIsNeverDowngraded()
    {
        Assert.Equal(UpdateKind.UpToDate, UpdatePlanner.Plan("0.3.0", "1.0.6", Latest, 326, Hash));
        Assert.Equal(UpdateKind.UpToDate, UpdatePlanner.Plan("0.3.0", "1.0.5", Latest, 326, Hash));
    }

    [Fact]
    public void TheSameModWithAnotherLoaderRepatches() =>
        Assert.Equal(UpdateKind.LoaderAndMod, UpdatePlanner.Plan("0.2.0", "1.0.5", Latest, 326, Hash));

    [Fact]
    public void AReleaseForAnotherGameBuildIsIncompatible()
    {
        Assert.Equal(UpdateKind.Incompatible, UpdatePlanner.Plan("0.1.0", "1.0.6", Latest, 400, Hash));
        Assert.Equal(UpdateKind.Incompatible, UpdatePlanner.Plan("0.1.0", "1.0.6", Latest, 326, new string('0', 128)));
    }

    [Fact]
    public void NothingInstalledYetCountsAsAnUpdate() =>
        Assert.Equal(UpdateKind.LoaderAndMod, UpdatePlanner.Plan("", "", Latest, 326, Hash));
}
