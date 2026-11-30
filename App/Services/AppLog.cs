using System.Collections.Concurrent;

namespace EmberInstaller.Services;

/// <summary>The installer's log: a file in app storage (rotated at 2 MB) plus a live feed for the UI.</summary>
public static class AppLog
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly object Lock = new();
    private static readonly ConcurrentQueue<string> Recent = new();

    public static string FilePath => Path.Combine(FileSystem.AppDataDirectory, "logs", "installer.log");

    public static event Action<string>? Line;

    public static void Write(string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}";
        lock (Lock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes)
                    File.Move(FilePath, FilePath + ".1", overwrite: true);
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
            catch (IOException)
            {
                // Logging must never take the installer down
            }
        }

        Recent.Enqueue(line);
        while (Recent.Count > 500) Recent.TryDequeue(out _);
        Line?.Invoke(line);
    }

    public static IReadOnlyList<string> RecentLines => Recent.ToArray();

    public static string ReadAll()
    {
        lock (Lock)
        {
            var parts = new[] { FilePath + ".1", FilePath }.Where(File.Exists).Select(File.ReadAllText);
            return string.Concat(parts);
        }
    }
}
