using EmberInstaller.Services;

namespace EmberInstaller.Views;

public partial class HomePage : ContentPage
{
    public HomePage()
    {
        InitializeComponent();
        var config = Game.Config;
        TitleLabel.Text = $"{config.ModName} Installer";
        SubtitleLabel.Text = config.GameName;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshAsync();
    }

    private async void OnRefresh(object? sender, EventArgs e) => await RefreshAsync();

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
