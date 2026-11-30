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

public enum UpdateKind
{
    /// <summary>The installed mod and Lime Loader are the latest.</summary>
    UpToDate,

    /// <summary>A newer mod release for the same Lime Loader: reinstall the mod files only.</summary>
    ModOnly,

    /// <summary>The newer release needs a different Lime Loader: re-patch the game (cache invalidated), then the mod.</summary>
    LoaderAndMod,

    /// <summary>A newer release exists but does not support the installed game build.</summary>
    Incompatible,
}

public static class UpdatePlanner
{
    public static UpdateKind Plan(string installedModVersion, string installedLimeLoaderVersion, ReleaseManifest latest,
        long gameVersionCode, string gameLibIl2CppSha512)
    {
        bool newerMod = !SemVersion.TryParse(installedModVersion, out var mod) || latest.ModVersion > mod;
        bool otherLoader = !SemVersion.TryParse(installedLimeLoaderVersion, out var lime) || latest.LimeLoaderVersion != lime;
        if (!newerMod && !otherLoader) return UpdateKind.UpToDate;
        // Never move to an older mod release, whatever its Lime Loader
        if (SemVersion.TryParse(installedModVersion, out var installed) && latest.ModVersion < installed) return UpdateKind.UpToDate;
        if (CompatibilityCheck.Check(latest, gameVersionCode, gameLibIl2CppSha512) != Compatibility.Supported) return UpdateKind.Incompatible;
        return otherLoader ? UpdateKind.LoaderAndMod : UpdateKind.ModOnly;
    }
}
