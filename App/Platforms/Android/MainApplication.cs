using Android.App;
using Android.Runtime;
using EmberInstaller.Services;

namespace EmberInstaller;

[Application]
public class MainApplication(IntPtr handle, JniHandleOwnership ownership) : MauiApplication(handle, ownership)
{
    public override void OnCreate()
    {
        // An exception that escapes a button handler reaches the UI thread here. Log it and keep the app open: every
        // task saves its progress, so a stray error must not close the installer in the middle of one.
        AndroidEnvironment.UnhandledExceptionRaiser += (_, e) =>
        {
            AppLog.Write("Unhandled error (the installer kept running): " + e.Exception);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Write("Unobserved task error: " + e.Exception);
            e.SetObserved();
        };
        base.OnCreate();
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
