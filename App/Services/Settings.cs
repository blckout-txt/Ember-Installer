namespace EmberInstaller.Services;

/// <summary>User settings, kept in the app's private preferences.</summary>
public static class Settings
{
    /// <summary>How long the startup task runs the reinstalled store game (10-30 s) before closing it.</summary>
    public static int LaunchSeconds
    {
        get => Math.Clamp(Preferences.Default.Get("launch_seconds", 15), 10, 30);
        set => Preferences.Default.Set("launch_seconds", Math.Clamp(value, 10, 30));
    }

    /// <summary>Offer the startup task by notification after the headset restarts.</summary>
    public static bool PromptOnReboot
    {
        get => Preferences.Default.Get("prompt_on_reboot", true);
        set => Preferences.Default.Set("prompt_on_reboot", value);
    }

    public static bool CheckForUpdates
    {
        get => Preferences.Default.Get("check_updates", true);
        set => Preferences.Default.Set("check_updates", value);
    }

    public static bool IncludePrereleases
    {
        get => Preferences.Default.Get("include_prereleases", false);
        set => Preferences.Default.Set("include_prereleases", value);
    }

    /// <summary>How many verified backups to keep (the newest verified one is always kept).</summary>
    public static int BackupRetention
    {
        get => Math.Clamp(Preferences.Default.Get("backup_retention", 3), 1, 20);
        set => Preferences.Default.Set("backup_retention", Math.Clamp(value, 1, 20));
    }

    public static bool SetupComplete
    {
        get => Preferences.Default.Get("setup_complete", false);
        set => Preferences.Default.Set("setup_complete", value);
    }
}
