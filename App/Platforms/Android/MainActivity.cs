using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace EmberInstaller;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout |
                           ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Handle(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Handle(intent);
        if (StartupPrompt.RunRequested) Views.HomePage.Current?.RunPendingStartupTask();
    }

    private void Handle(Intent? intent)
    {
        if (intent?.GetStringExtra(StartupPrompt.ActionExtra) != StartupPrompt.RunAction) return;
        intent.RemoveExtra(StartupPrompt.ActionExtra);
        StartupPrompt.Cancel(this);
        StartupPrompt.RunRequested = true;
    }
}
