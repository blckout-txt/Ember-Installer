namespace EmberInstaller.Logic;

public enum BootPrompt
{
    /// <summary>Nothing to do: setup is not done, prompting is off, or this boot was already handled.</summary>
    None,

    /// <summary>The headset restarted since the last startup task: offer it.</summary>
    Prompt,

    /// <summary>The user snoozed the prompt and the snooze has not run out.</summary>
    Snoozed,
}

/// <summary>
/// Whether this boot still needs the startup task. Reboots are recognised by Android's boot counter, or (where that
/// is missing, -1) by the boot time moving by more than a minute (the computed boot time jitters by a second or two).
/// </summary>
public static class BootCheck
{
    public static BootPrompt Evaluate(bool setupComplete, bool promptEnabled, int bootCount, long bootTime,
        int handledBootCount, long handledBootTime, long snoozeUntil, long now)
    {
        if (!setupComplete || !promptEnabled) return BootPrompt.None;
        bool rebooted = bootCount >= 0 && handledBootCount >= 0
            ? bootCount != handledBootCount
            : Math.Abs(bootTime - handledBootTime) > 60;
        if (!rebooted) return BootPrompt.None;
        return now < snoozeUntil ? BootPrompt.Snoozed : BootPrompt.Prompt;
    }
}

public enum PatchSource
{
    /// <summary>Same game build and a cached patched build exists: install it.</summary>
    Cache,

    /// <summary>The game changed (or the cache is gone): patch the newly installed store build.</summary>
    Repatch,
}

public enum ModUpdateDecision
{
    /// <summary>The game did not change: nothing to do beyond verifying the mod files.</summary>
    None,

    /// <summary>The game changed and the latest release supports it: install that release.</summary>
    UpdateMod,

    /// <summary>The game changed and no release supports it yet: warn, and let the user keep it modded or go vanilla.</summary>
    Unsupported,
}

public static class StartupDecisions
{
    public static PatchSource ChoosePatchSource(long baselineVersionCode, long installedVersionCode, bool cachedBuildExists) =>
        baselineVersionCode == installedVersionCode && cachedBuildExists ? PatchSource.Cache : PatchSource.Repatch;

    public static ModUpdateDecision ForGameUpdate(IReadOnlyCollection<UpdateSignal> signals, Compatibility latestRelease) =>
        signals.Count == 0 ? ModUpdateDecision.None
        : latestRelease == Compatibility.Supported ? ModUpdateDecision.UpdateMod
        : ModUpdateDecision.Unsupported;
}
