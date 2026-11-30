using Android.Content;

namespace EmberInstaller.Services;

/// <summary>Opens the game's Meta store page: the store app links from gameconfig.json first, the web page last.</summary>
public static class StoreLauncher
{
    public static Task OpenAsync() => MainThread.InvokeOnMainThreadAsync(() =>
    {
        var context = Android.App.Application.Context;
        var store = Game.Config.Store;
        foreach (var uri in store.AppUris.Append(store.WebUrl))
        {
            try
            {
                var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(uri));
                intent.AddFlags(ActivityFlags.NewTask);
                context.StartActivity(intent);
                AppLog.Write($"Opened the store page ({uri})");
                return;
            }
            catch (ActivityNotFoundException)
            {
                AppLog.Write($"Nothing on the headset opens {uri}; trying the next link");
            }
        }

        throw new InvalidOperationException($"Could not open the store page. Open the Meta store and find {Game.Config.GameName} yourself.");
    });
}
