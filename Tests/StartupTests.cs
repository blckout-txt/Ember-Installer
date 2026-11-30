using EmberInstaller.Logic;

namespace EmberInstaller.Tests;

public class StartupTests
{
    private static BootPrompt Check(bool setup = true, bool enabled = true, int count = 12, long time = 1000, int handledCount = 11,
        long handledTime = 500, long snooze = 0, long now = 2000) =>
        BootCheck.Evaluate(setup, enabled, count, time, handledCount, handledTime, snooze, now);

    [Fact]
    public void ARebootPromptsForTheStartupTask() => Assert.Equal(BootPrompt.Prompt, Check());

    [Fact]
    public void TheSameBootDoesNotPromptAgain() => Assert.Equal(BootPrompt.None, Check(handledCount: 12, handledTime: 1000));

    [Fact]
    public void NoPromptBeforeSetupOrWhenTurnedOff()
    {
        Assert.Equal(BootPrompt.None, Check(setup: false));
        Assert.Equal(BootPrompt.None, Check(enabled: false));
    }

    [Fact]
    public void SnoozingHoldsThePromptUntilItRunsOut()
    {
        Assert.Equal(BootPrompt.Snoozed, Check(snooze: 3000, now: 2000));
        Assert.Equal(BootPrompt.Prompt, Check(snooze: 3000, now: 3001));
    }

    [Fact]
    public void WithoutABootCounterTheBootTimeDecides()
    {
        Assert.Equal(BootPrompt.None, Check(count: -1, handledCount: -1, time: 1000, handledTime: 1001)); // jitter
        Assert.Equal(BootPrompt.Prompt, Check(count: -1, handledCount: -1, time: 5000, handledTime: 1000));
        Assert.Equal(BootPrompt.Prompt, Check(count: 12, handledCount: -1, time: 5000, handledTime: 1000));
    }

    [Theory]
    [InlineData(326, 326, true, PatchSource.Cache)]
    [InlineData(326, 326, false, PatchSource.Repatch)]
    [InlineData(326, 327, true, PatchSource.Repatch)]
    public void TheCachedBuildIsUsedOnlyForTheSameGameBuild(long baseline, long installed, bool cached, PatchSource expected) =>
        Assert.Equal(expected, StartupDecisions.ChoosePatchSource(baseline, installed, cached));

    [Fact]
    public void GameUpdatesUpdateTheModOrWarn()
    {
        Assert.Equal(ModUpdateDecision.None, StartupDecisions.ForGameUpdate([], Compatibility.UnsupportedVersionCode));
        Assert.Equal(ModUpdateDecision.UpdateMod, StartupDecisions.ForGameUpdate([UpdateSignal.VersionCode], Compatibility.Supported));
        Assert.Equal(ModUpdateDecision.Unsupported, StartupDecisions.ForGameUpdate([UpdateSignal.LibIl2CppHash], Compatibility.DifferentGameBinary));
    }
}
