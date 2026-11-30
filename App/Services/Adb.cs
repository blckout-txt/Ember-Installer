using DanTheMan827.OnDeviceADB;
using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>
/// The headset, through OnDeviceADB: the app runs its own adb server and connects to the headset's Wireless
/// debugging (normally on the loopback address). Every privileged operation (shell, push/pull, installs, Android/data)
/// goes through here.
/// <para>
/// OnDeviceADB 5d12ed0 has typed calls for the server, connect/disconnect, devices, shell and Wi-Fi debugging;
/// pair, push, pull and install are plain adb commands through <see cref="AdbWrapper.RunAdbCommandAsync"/>, as
/// mbf-launcher and ADVR-ModManager do.
/// </para>
/// </summary>
public static class Adb
{
    private const string HostKey = "adb_host", PortKey = "adb_connect_port";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static string? _device;

    /// <summary>The connected device's serial ("host:port"), or null.</summary>
    public static string? Device => _device;

    public static string SavedHost => Preferences.Default.Get(HostKey, "127.0.0.1");
    public static int SavedPort => Preferences.Default.Get(PortKey, 0);

    public static event Action? ConnectionChanged;

    /// <summary>
    /// Pairs with Wireless debugging's "Pair device with pairing code" (pairing port and code), then connects on the
    /// separate connection port and saves host and port for reconnecting. The pairing code is never stored.
    /// </summary>
    public static async Task PairAndConnectAsync(string host, int pairingPort, string code, int connectPort)
    {
        await AdbWrapper.StartServerAsync();
        var pair = await AdbWrapper.RunAdbCommandAsync("pair", $"{host}:{pairingPort}", code.Trim());
        var output = (pair.Output + pair.Error).Trim();
        if (pair.ExitCode != 0 || !output.Contains("Successfully paired", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Pairing failed: " + (output.Length > 0 ? output : $"adb exited with {pair.ExitCode}"));
        AppLog.Write($"Paired with {host}:{pairingPort}");
        await ConnectAsync(host, connectPort);
    }

    /// <summary>Connects to Wireless debugging's connection port and remembers it.</summary>
    public static async Task ConnectAsync(string host, int port)
    {
        var serial = await AdbWrapper.ConnectAsync(host, port);
        var device = (await AdbWrapper.GetDevicesAsync()).FirstOrDefault(d => d.Name == serial);
        if (device == null || !device.Authorized)
            throw new IOException($"Connected to {serial}, but the headset has not authorized this app. Pair again.");

        _device = serial;
        Preferences.Default.Set(HostKey, host);
        Preferences.Default.Set(PortKey, port);
        AppLog.Write($"Connected to {serial}");

        // Lets the app switch Wireless debugging on and read its port after a reboot (see EnsureConnectedAsync)
        await AdbWrapper.GrantPermissionsAsync(serial);
        ConnectionChanged?.Invoke();
    }

    /// <summary>
    /// Makes sure a device is connected: keeps a live connection, else reconnects to the saved port, else (once this
    /// app holds WRITE_SECURE_SETTINGS and READ_LOGS) switches Wireless debugging on and finds its new port, as the
    /// port changes after a reboot. Returns false when the user has to pair or enter a port.
    /// </summary>
    public static async Task<bool> EnsureConnectedAsync()
    {
        await Gate.WaitAsync();
        try
        {
            await AdbWrapper.StartServerAsync();
            var devices = await AdbWrapper.GetDevicesAsync();
            if (_device != null && devices.Any(d => d.Name == _device && d.Authorized)) return true;

            var authorized = devices.FirstOrDefault(d => d.Authorized);
            if (authorized != null)
            {
                _device = authorized.Name;
                ConnectionChanged?.Invoke();
                return true;
            }

            if (SavedPort > 0 && await TryConnect(SavedHost, SavedPort)) return true;

            if (CanToggleWirelessDebugging())
            {
                AppLog.Write("Turning Wireless debugging on to reconnect");
                int port = await AdbWrapper.EnableAdbWiFiAsync(cycle: true);
                if (port > 0 && await TryConnect("127.0.0.1", port)) return true;
            }

            _device = null;
            ConnectionChanged?.Invoke();
            return false;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<bool> TryConnect(string host, int port)
    {
        try
        {
            await ConnectAsync(host, port);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Write($"Reconnect to {host}:{port} failed: {ex.Message}");
            return false;
        }
    }

    private static bool CanToggleWirelessDebugging()
    {
        var context = Android.App.Application.Context;
        return context.CheckSelfPermission("android.permission.WRITE_SECURE_SETTINGS") == Android.Content.PM.Permission.Granted
               && context.CheckSelfPermission("android.permission.READ_LOGS") == Android.Content.PM.Permission.Granted;
    }

    public static async Task ForgetAsync()
    {
        if (_device != null) await AdbWrapper.DisconnectAsync(_device);
        _device = null;
        Preferences.Default.Remove(PortKey);
        ConnectionChanged?.Invoke();
    }

    private static string RequireDevice() =>
        _device ?? throw new InvalidOperationException("The headset is not connected. Connect it on the Home page.");

    // ---- commands --------------------------------------------------------------------------------------

    /// <summary>Runs a shell command line on the headset.</summary>
    public static async Task<ExitInfo> ShellRawAsync(string command)
    {
        var result = await AdbWrapper.RunAdbCommandAsync("-s", RequireDevice(), "shell", command);
        return result;
    }

    /// <summary>Runs a shell command line and returns its output; throws with its error output if it fails.</summary>
    public static async Task<string> ShellAsync(string command)
    {
        var result = await ShellRawAsync(command);
        if (result.ExitCode != 0)
            throw new IOException($"`{Shorten(command)}` failed ({result.ExitCode}): {(result.Error + result.Output).Trim()}");
        return result.Output;
    }

    public static async Task<bool> ExistsAsync(string devicePath) =>
        (await ShellRawAsync($"[ -e {DevicePath.Quote(devicePath)} ]")).ExitCode == 0;

    public static async Task PushAsync(string localPath, string devicePath)
    {
        var result = await AdbWrapper.RunAdbCommandAsync("-s", RequireDevice(), "push", localPath, devicePath);
        if (result.ExitCode != 0) throw new IOException($"Copying {Path.GetFileName(localPath)} to the headset failed: {(result.Error + result.Output).Trim()}");
    }

    public static async Task PullAsync(string devicePath, string localPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        var result = await AdbWrapper.RunAdbCommandAsync("-s", RequireDevice(), "pull", devicePath, localPath);
        if (result.ExitCode != 0) throw new IOException($"Copying {devicePath} from the headset failed: {(result.Error + result.Output).Trim()}");
    }

    /// <summary>Installs a base APK and its splits as one package (adb install-multiple).</summary>
    public static async Task InstallAsync(IReadOnlyList<string> apks)
    {
        var args = new List<string> { "-s", RequireDevice(), apks.Count > 1 ? "install-multiple" : "install", "-r" };
        args.AddRange(apks);
        var result = await AdbWrapper.RunAdbCommandAsync(args.ToArray());
        var output = (result.Output + result.Error).Trim();
        if (result.ExitCode != 0 || !output.Contains("Success", StringComparison.Ordinal))
            throw new IOException("Installing failed: " + output);
    }

    public static async Task UninstallAsync(string packageName)
    {
        var result = await AdbWrapper.RunAdbCommandAsync("-s", RequireDevice(), "uninstall", packageName);
        var output = (result.Output + result.Error).Trim();
        if (result.ExitCode != 0 || !output.Contains("Success", StringComparison.Ordinal))
            throw new IOException("Uninstalling failed: " + output);
    }

    private static string Shorten(string command) => command.Length > 120 ? command[..117] + "..." : command;
}
