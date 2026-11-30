using EmberInstaller.Services;

namespace EmberInstaller.Views;

public partial class HomePage : ContentPage
{
    /// <summary>The Home page while it is alive, for the notification's Run.</summary>
    public static HomePage? Current { get; private set; }

    private bool _prompted;

    public HomePage()
    {
        InitializeComponent();
        Current = this;
        var config = Game.Config;
        TitleLabel.Text = $"{config.ModName} Installer";
        SubtitleLabel.Text = config.GameName;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await Permissions.RequestAsync<Permissions.PostNotifications>();
        if (StartupPrompt.RunRequested)
        {
            RunPendingStartupTask();
            return;
        }

        await RefreshAsync();
        await OfferStartupTaskAsync();
        await CheckUpdatesAsync(force: false);
    }

    private async Task CheckUpdatesAsync(bool force)
    {
        try
        {
            var available = await UpdateService.CheckAsync(force);
            UpdatePanel.IsVisible = available != null && available.Kind != Logic.UpdateKind.Incompatible;
            if (available != null)
                UpdateLabel.Text = available.Kind == Logic.UpdateKind.LoaderAndMod
                    ? $"{Game.Config.ModName} {available.Release.Manifest.ModVersionText} is out, with Lime Loader {available.Release.Manifest.LimeLoaderVersionText} (the game is re-patched)."
                    : $"{Game.Config.ModName} {available.Release.Manifest.ModVersionText} is out.";
        }
        catch (Exception ex)
        {
            AppLog.Write("Update check failed: " + ex.Message);
        }
    }

    private async void OnUpdate(object? sender, EventArgs e)
    {
        TaskPage.Next = ("Update", UpdateFlow.CreateRunner, true);
        await Shell.Current.GoToAsync(nameof(TaskPage));
    }

    /// <summary>The app opened after a reboot without the notification being used: ask here (Run / Snooze / Skip).</summary>
    private async Task OfferStartupTaskAsync()
    {
        if (_prompted || StartupPrompt.Check() != Logic.BootPrompt.Prompt) return;
        _prompted = true;
        var choice = await DisplayActionSheet("Perform Startup Task: the headset restarted. Reinstall the game from the store to refresh its Meta sign-in, then restore the mod?",
            null, null, "Run", "Snooze 30 min", "Skip");
        var context = Android.App.Application.Context;
        switch (choice)
        {
            case "Run": await OpenStartupTaskAsync(autoStart: true); break;
            case "Snooze 30 min": StartupPrompt.Snooze(context); break;
            case "Skip": StartupPrompt.Skip(context); break;
        }
    }

    /// <summary>Opens the startup task because the user chose Run on the notification.</summary>
    public void RunPendingStartupTask()
    {
        StartupPrompt.RunRequested = false;
        Dispatcher.Dispatch(async () => await OpenStartupTaskAsync(autoStart: true));
    }

    private static async Task OpenStartupTaskAsync(bool autoStart)
    {
        TaskPage.Next = ("Startup task", StartupFlow.CreateRunner, autoStart);
        await Shell.Current.GoToAsync(nameof(TaskPage));
    }

    private async void OnStartup(object? sender, EventArgs e)
    {
        if (!Settings.SetupComplete)
        {
            await DisplayAlert("Setup first", "Run setup before the startup task.", "OK");
            return;
        }

        await OpenStartupTaskAsync(autoStart: false);
    }

    private async void OnKeepModded(object? sender, EventArgs e)
    {
        StartupFlow.KeepModded();
        await RefreshAsync();
    }

    private async void OnSwitchVanilla(object? sender, EventArgs e)
    {
        if (!await DisplayAlert("Switch to the unmodded game",
                "This backs up the game's data, replaces the patched game with the store build and restores the data. Setup can patch it again later.", "Switch", "Cancel"))
            return;
        TaskPage.Next = ("Switch to the unmodded game", VanillaFlow.CreateRunner, false);
        await Shell.Current.GoToAsync(nameof(TaskPage));
    }

    private async void OnRefresh(object? sender, EventArgs e)
    {
        await RefreshAsync();
        await CheckUpdatesAsync(force: true);
    }

    private async Task RefreshAsync()
    {
        var config = Game.Config;
        StatusList.Clear();
        bool connected = false;
        try
        {
            connected = await Adb.EnsureConnectedAsync();
        }
        catch (Exception ex)
        {
            AppLog.Write("Connection check failed: " + ex.Message);
        }

        AddRow("Headset", connected ? $"connected ({Adb.Device})" : "not connected");
        if (connected)
        {
            try
            {
                var game = await DeviceGame.GetInstalledAsync();
                AddRow("Game", game == null ? "not installed" : $"{game.VersionName} (versionCode {game.VersionCode})");
            }
            catch (Exception ex)
            {
                AddRow("Game", "could not check: " + ex.Message);
            }
        }

        var mod = ModInstaller.Current;
        AddRow(config.ModName, mod == null ? "not installed" : $"{mod.ModVersion} (Lime Loader {mod.LimeLoaderVersion})");
        AddRow("Setup", Settings.SetupComplete ? "complete" : SetupFlow.CreateRunner().HasUnfinished ? "unfinished, resume it below" : "not run yet");

        var notice = StartupFlow.UpdateNotice;
        NoticePanel.IsVisible = notice != null;
        NoticeLabel.Text = notice ?? "";
        StartupButton.IsVisible = Settings.SetupComplete;
        if (StartupFlow.CreateRunner().HasUnfinished) StartupButton.Text = "Resume startup task";
        else StartupButton.Text = "Perform startup task";

        ConnectButton.Text = connected ? "Reconnect headset" : "Connect headset";
        SetupButton.Text = Settings.SetupComplete ? "Re-run setup" : SetupFlow.CreateRunner().HasUnfinished ? "Resume setup" : "Run setup";
    }

    private void AddRow(string name, string value)
    {
        StatusList.Add(new Label
        {
            FormattedText = new FormattedString
            {
                Spans =
                {
                    new Span { Text = name + "   ", TextColor = (Color)Application.Current!.Resources["MidGray"] },
                    new Span { Text = value, TextColor = (Color)Application.Current!.Resources["LightGray"] },
                },
            },
        });
    }

    private async void OnConnect(object? sender, EventArgs e) => await Shell.Current.GoToAsync(nameof(ConnectPage));

    private async void OnSetup(object? sender, EventArgs e)
    {
        if (Settings.SetupComplete && !await DisplayAlert("Re-run setup",
                "Setup replaces the game with a freshly patched build and reinstalls the mod, backing up your data first. Continue?", "Re-run", "Cancel"))
            return;
        if (Settings.SetupComplete) SetupFlow.CreateRunner().Reset();
        TaskPage.Next = ("Setup", SetupFlow.CreateRunner, false);
        await Shell.Current.GoToAsync(nameof(TaskPage));
    }
}
