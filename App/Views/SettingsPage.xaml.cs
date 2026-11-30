using EmberInstaller.Logic;
using EmberInstaller.Services;
using Settings = EmberInstaller.Services.Settings;

namespace EmberInstaller.Views;

public partial class SettingsPage : ContentPage
{
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        var config = Game.Config;
        AboutLabel.Text = $"{config.ModName} Installer {AppInfo.Current.VersionString} for {config.GameName} ({config.PackageName}). " +
                          $"Releases: {config.Releases.Owner}/{config.Releases.Repository}. Free software under GPL-3.0; a fork of LimeLoader Installer, using OnDeviceADB.";
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _loading = true;
        LaunchSlider.Value = Settings.LaunchSeconds;
        PromptSwitch.IsToggled = Settings.PromptOnReboot;
        UpdatesSwitch.IsToggled = Settings.CheckForUpdates;
        PrereleaseSwitch.IsToggled = Settings.IncludePrereleases;
        RetentionStepper.Value = Settings.BackupRetention;
        _loading = false;
        ShowValues();
    }

    private void ShowValues()
    {
        LaunchLabel.Text = $"Run the store game for {Settings.LaunchSeconds} seconds";
        RetentionLabel.Text = $"Keep {Settings.BackupRetention} verified backup{(Settings.BackupRetention == 1 ? "" : "s")}";
    }

    private void OnLaunchChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_loading) return;
        Settings.LaunchSeconds = (int)Math.Round(e.NewValue);
        ShowValues();
    }

    private void OnRetentionChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_loading) return;
        Settings.BackupRetention = (int)e.NewValue;
        ShowValues();
    }

    private void OnPromptToggled(object? sender, ToggledEventArgs e) { if (!_loading) Settings.PromptOnReboot = e.Value; }
    private void OnUpdatesToggled(object? sender, ToggledEventArgs e) { if (!_loading) Settings.CheckForUpdates = e.Value; }
    private void OnPrereleaseToggled(object? sender, ToggledEventArgs e) { if (!_loading) Settings.IncludePrereleases = e.Value; }

    private async void OnRerunSetup(object? sender, EventArgs e)
    {
        if (!await DisplayAlert("Re-run setup", "Setup replaces the game with a freshly patched build and reinstalls the mod, backing up your data first. Continue?", "Re-run", "Cancel"))
            return;
        SetupFlow.CreateRunner().Reset();
        TaskPage.Next = ("Setup", SetupFlow.CreateRunner, false);
        await Shell.Current.GoToAsync(nameof(TaskPage));
    }

    private async void OnRestore(object? sender, EventArgs e)
    {
        try
        {
            if (!await Adb.EnsureConnectedAsync())
            {
                StatusLabel.Text = "Connect the headset first.";
                return;
            }

            var backups = (await BackupService.ListAsync()).Where(b => b.Verified).ToList();
            if (backups.Count == 0)
            {
                StatusLabel.Text = "There are no verified backups.";
                return;
            }

            var labels = backups.Select(b => $"{b.Id} ({b.Kind}, versionCode {b.GameVersionCode})").ToArray();
            var choice = await DisplayActionSheet("Restore which backup?", "Cancel", null, labels);
            var index = Array.IndexOf(labels, choice);
            if (index < 0) return;
            var backup = backups[index];
            var plan = new Recovery.Plan(backup,
                backup.Kind != BackupKind.Vanilla && ModInstaller.Current is { } m ? Patching.Cached(backup.GameVersionCode, m.LimeLoaderVersion) : null,
                labels[index]);
            if (!await DisplayAlert("Restore", $"Restore {plan.Description}? The game's current data is replaced.", "Restore", "Cancel")) return;
            StatusLabel.Text = "Restoring...";
            await Task.Run(() => Recovery.RestoreAsync(plan, text => MainThread.BeginInvokeOnMainThread(() => StatusLabel.Text = text), CancellationToken.None));
            StatusLabel.Text = "Restored " + backup.Id;
        }
        catch (Exception ex)
        {
            StatusLabel.Text = "Restore failed: " + ex.Message;
            AppLog.Write("Restore failed: " + ex);
        }
    }

    private async void OnClearCache(object? sender, EventArgs e)
    {
        if (!await DisplayAlert("Clear cache", "Delete downloaded releases and cached patched builds? The next startup task or update patches the game again.", "Clear", "Cancel"))
            return;
        Patching.ClearCache();
        var downloads = Path.Combine(FileSystem.CacheDirectory, "downloads");
        if (Directory.Exists(downloads)) Directory.Delete(downloads, true);
        StatusLabel.Text = "Cache cleared.";
    }

    private async void OnViewLogs(object? sender, EventArgs e) => await Shell.Current.GoToAsync("//LogsPage");

    private async void OnForget(object? sender, EventArgs e)
    {
        await Adb.ForgetAsync();
        StatusLabel.Text = "Forgot the saved connection. Pair again from the Home page.";
    }
}
