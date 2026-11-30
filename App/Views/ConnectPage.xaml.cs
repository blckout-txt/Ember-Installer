using EmberInstaller.Services;

namespace EmberInstaller.Views;

public partial class ConnectPage : ContentPage
{
    public ConnectPage()
    {
        InitializeComponent();
        HostEntry.Text = Adb.SavedHost;
        if (Adb.SavedPort > 0) ConnectPortEntry.Text = Adb.SavedPort.ToString();
    }

    private void OnOpenSettings(object? sender, EventArgs e)
    {
        var intent = new Android.Content.Intent(Android.Provider.Settings.ActionApplicationDevelopmentSettings);
        intent.AddFlags(Android.Content.ActivityFlags.NewTask);
        Android.App.Application.Context.StartActivity(intent);
    }

    private async void OnPair(object? sender, EventArgs e)
    {
        if (!int.TryParse(PairPortEntry.Text, out var pairPort) || !int.TryParse(ConnectPortEntry.Text, out var connectPort) || string.IsNullOrWhiteSpace(CodeEntry.Text))
        {
            StatusLabel.Text = "Enter the pairing port, the code and the connection port.";
            return;
        }

        await Run(() => Adb.PairAndConnectAsync(HostEntry.Text.Trim(), pairPort, CodeEntry.Text, connectPort));
    }

    private async void OnConnect(object? sender, EventArgs e)
    {
        if (!int.TryParse(ConnectPortEntry.Text, out var port))
        {
            StatusLabel.Text = "Enter the connection port.";
            return;
        }

        await Run(() => Adb.ConnectAsync(HostEntry.Text.Trim(), port));
    }

    private async Task Run(Func<Task> action)
    {
        PairButton.IsEnabled = ConnectButton.IsEnabled = false;
        Busy.IsRunning = true;
        StatusLabel.Text = "Working...";
        try
        {
            await action();
            CodeEntry.Text = "";
            StatusLabel.Text = $"Connected ({Adb.Device}). The installer reconnects by itself from now on.";
            await Shell.Current.GoToAsync("..");
        }
        catch (Exception ex)
        {
            StatusLabel.Text = ex.Message;
            AppLog.Write("Connect failed: " + ex);
        }
        finally
        {
            PairButton.IsEnabled = ConnectButton.IsEnabled = true;
            Busy.IsRunning = false;
        }
    }
}
