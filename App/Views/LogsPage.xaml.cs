using EmberInstaller.Services;

namespace EmberInstaller.Views;

public partial class LogsPage : ContentPage
{
    public LogsPage() => InitializeComponent();

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Load();
    }

    private void Load()
    {
        var text = AppLog.ReadAll();
        LogLabel.Text = text.Length > 60000 ? "…" + text[^60000..] : text;
        _ = LogScroll.ScrollToAsync(LogLabel, ScrollToPosition.End, false);
    }

    private void OnRefresh(object? sender, EventArgs e) => Load();

    private async void OnShare(object? sender, EventArgs e)
    {
        try
        {
            await Share.Default.RequestAsync(new ShareFileRequest("Ember Installer log", new ShareFile(AppLog.FilePath)));
        }
        catch (Exception ex)
        {
            AppLog.Write("Could not share the log: " + ex.Message);
        }
    }
}
