using Android.App;
using Android.Content;
using EmberInstaller.Logic;
using EmberInstaller.Services;
using Settings = EmberInstaller.Services.Settings;

namespace EmberInstaller;

/// <summary>
/// "Perform Startup Task" after a reboot: a notification with Run / Snooze / Skip (nothing runs until the user picks
/// Run), posted from BOOT_COMPLETED and checked again whenever the app opens in case the broadcast was missed.
/// </summary>
public static class StartupPrompt
{
    private const string Channel = "startup_task";
    private const int NotificationId = 4101;
    public const string ActionExtra = "ember_action", RunAction = "run_startup";
    private const string SnoozeAction = "com.blckout.emberinstaller.SNOOZE", SkipAction = "com.blckout.emberinstaller.SKIP",
        RenotifyAction = "com.blckout.emberinstaller.RENOTIFY";
    private static readonly TimeSpan SnoozeFor = TimeSpan.FromMinutes(30);

    /// <summary>Set when the app was opened from the notification's Run; consumed by the Home page.</summary>
    public static bool RunRequested { get; set; }

    public static BootPrompt Check() => BootCheck.Evaluate(
        Settings.SetupComplete, Settings.PromptOnReboot, Tasks.BootCount, Tasks.BootTime,
        Preferences.Default.Get("handled_boot_count", -1), Preferences.Default.Get("handled_boot_time", 0L),
        Preferences.Default.Get("snooze_until", 0L), DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    public static void Notify(Context context)
    {
        var manager = (NotificationManager)context.GetSystemService(Context.NotificationService)!;
        manager.CreateNotificationChannel(new NotificationChannel(Channel, "Startup task", NotificationImportance.High)
        {
            Description = "Offers the startup task after the headset restarts",
        });

        var config = Game.Config;
        var builder = new Notification.Builder(context, Channel)
            .SetSmallIcon(Resource.Mipmap.appicon)
            .SetContentTitle("Perform Startup Task")
            .SetContentText($"Refresh {config.GameName}'s Meta sign-in and restore {config.ModName}.")
            .SetStyle(new Notification.BigTextStyle().BigText(
                $"The headset restarted. The startup task reinstalls {config.GameName} from the store (refreshing its Meta sign-in so multiplayer works), then puts {config.ModName} back. Your data is backed up first."))
            .SetContentIntent(RunIntent(context))
            .SetAutoCancel(true)
            .AddAction(new Notification.Action.Builder(null, "Run", RunIntent(context)).Build())
            .AddAction(new Notification.Action.Builder(null, "Snooze 30 min", Broadcast(context, SnoozeAction)).Build())
            .AddAction(new Notification.Action.Builder(null, "Skip", Broadcast(context, SkipAction)).Build());
        manager.Notify(NotificationId, builder.Build());
        AppLog.Write("Posted the startup task notification");
    }

    public static void Snooze(Context context)
    {
        var until = DateTimeOffset.UtcNow + SnoozeFor;
        Preferences.Default.Set("snooze_until", until.ToUnixTimeSeconds());
        var alarms = (AlarmManager)context.GetSystemService(Context.AlarmService)!;
        alarms.Set(AlarmType.Rtc, until.ToUnixTimeMilliseconds(), Broadcast(context, RenotifyAction));
        Cancel(context);
        AppLog.Write("Startup task snoozed for 30 minutes");
    }

    public static void Skip(Context context)
    {
        Tasks.RecordBoot();
        Preferences.Default.Remove("snooze_until");
        Cancel(context);
        AppLog.Write("Startup task skipped for this boot");
    }

    public static void Cancel(Context context) =>
        ((NotificationManager)context.GetSystemService(Context.NotificationService)!).Cancel(NotificationId);

    private static PendingIntent RunIntent(Context context)
    {
        var intent = new Intent(context, typeof(MainActivity)).PutExtra(ActionExtra, RunAction).AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        return PendingIntent.GetActivity(context, 1, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    private static PendingIntent Broadcast(Context context, string action) =>
        PendingIntent.GetBroadcast(context, action.GetHashCode(), new Intent(context, typeof(StartupPromptReceiver)).SetAction(action),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

    /// <summary>Handles the notification's Snooze and Skip, and the snooze alarm.</summary>
    [BroadcastReceiver(Enabled = true, Exported = false)]
    public class StartupPromptReceiver : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (context == null) return;
            switch (intent?.Action)
            {
                case SnoozeAction: StartupPrompt.Snooze(context); break;
                case SkipAction: StartupPrompt.Skip(context); break;
                case RenotifyAction when StartupPrompt.Check() == BootPrompt.Prompt: StartupPrompt.Notify(context); break;
            }
        }
    }
}

/// <summary>After the headset boots: offer the startup task (never runs it by itself).</summary>
[BroadcastReceiver(Enabled = true, Exported = true, Permission = "android.permission.RECEIVE_BOOT_COMPLETED")]
[IntentFilter([Intent.ActionBootCompleted])]
public class BootReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context == null || intent?.Action != Intent.ActionBootCompleted) return;
        try
        {
            if (StartupPrompt.Check() == BootPrompt.Prompt) StartupPrompt.Notify(context);
        }
        catch (Exception ex)
        {
            AppLog.Write("Boot check failed: " + ex.Message);
        }
    }
}
