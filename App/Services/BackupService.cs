using EmberInstaller.Logic;

namespace EmberInstaller.Services;

/// <summary>
/// Backups on the headset under <c>&lt;deviceStorage&gt;/Backups/&lt;id&gt;/</c>: one folder per part plus manifest.json.
/// Each backup is a new folder, verified file by file before it counts, and old ones are pruned only after a new one
/// is verified, so the last good backup is never at risk.
/// </summary>
public static class BackupService
{
    public const string DataPart = "data", ObbPart = "obb", LimePart = "lime";

    private static GameConfig Config => Game.Config;
    private static string Q(string path) => DevicePath.Quote(path);

    public static string SourceOf(string part) => part switch
    {
        DataPart => Config.DataPath,
        ObbPart => Config.ObbPath,
        LimePart => Config.LimeBase,
        _ => throw new ArgumentException("Unknown backup part " + part),
    };

    public static async Task<BackupRecord> CreateAsync(BackupKind kind, IReadOnlyList<string> parts, long versionCode,
        Action<string> progress, CancellationToken token)
    {
        await DeviceGame.ForceStopAsync(); // nothing may change while it is copied
        var id = BackupRecord.NewId(kind, DateTimeOffset.UtcNow);
        var dir = DevicePath.Combine(Config.BackupsPath, id);
        var record = new BackupRecord { Id = id, Kind = kind, CreatedAt = DateTimeOffset.UtcNow, GameVersionCode = versionCode };
        AppLog.Write($"Backing up {string.Join(", ", parts)} to {dir}");

        foreach (var name in parts)
        {
            token.ThrowIfCancellationRequested();
            var source = SourceOf(name);
            if (!await Adb.ExistsAsync(source))
            {
                record.Parts.Add(new BackupPart { Name = name, Source = source, Folder = name, Absent = true });
                AppLog.Write($"  {name}: {source} does not exist, nothing to back up");
                continue;
            }

            progress($"Copying {name}...");
            var target = DevicePath.Combine(dir, name);
            await Adb.ShellAsync($"mkdir -p {Q(target)} && cp -a {Q(source)}/. {Q(target)}/");

            progress($"Verifying {name}...");
            var sourceHashes = await DeviceGame.HashTreeAsync(source);
            var copyHashes = await DeviceGame.HashTreeAsync(target);
            record.Parts.Add(new BackupPart { Name = name, Source = source, Folder = name, Files = sourceHashes });
            var problems = BackupVerification.Compare(sourceHashes, copyHashes);
            if (problems.Count > 0)
            {
                await WriteManifestAsync(dir, record);
                throw new IOException($"The {name} backup does not match the original ({problems.Count} files): {string.Join(", ", problems.Take(5))}");
            }

            AppLog.Write($"  {name}: {sourceHashes.Count} files verified");
        }

        record.Verified = true;
        await WriteManifestAsync(dir, record);
        AppLog.Write($"Backup {id} verified");
        await PruneAsync(id);
        return record;
    }

    public static async Task<List<BackupRecord>> ListAsync()
    {
        var records = new List<BackupRecord>();
        var listing = await Adb.ShellRawAsync($"ls -1 {Q(Config.BackupsPath)}");
        if (listing.ExitCode != 0) return records;
        foreach (var id in listing.Output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var manifest = await Adb.ShellRawAsync($"cat {Q(DevicePath.Combine(Config.BackupsPath, id, "manifest.json"))}");
            try
            {
                var record = manifest.ExitCode == 0 ? BackupRecord.Deserialize(manifest.Output) : null;
                if (record != null) records.Add(record);
            }
            catch (System.Text.Json.JsonException)
            {
                AppLog.Write($"Backup {id} has an unreadable manifest; ignoring it");
            }
        }

        return records.OrderByDescending(r => r.CreatedAt).ToList();
    }

    /// <summary>
    /// Restores parts of a verified backup over adb. Android/data is made writable for the game afterwards (the copies
    /// are owned by the shell). Each restored folder is checked against the backup's hashes.
    /// </summary>
    public static async Task RestoreAsync(BackupRecord record, IReadOnlyList<string> parts, Action<string> progress, CancellationToken token)
    {
        if (!record.Verified) throw new InvalidOperationException($"Backup {record.Id} was never verified; it is not restored.");
        await DeviceGame.ForceStopAsync();
        var dir = DevicePath.Combine(Config.BackupsPath, record.Id);

        foreach (var part in record.Parts.Where(p => parts.Contains(p.Name)))
        {
            token.ThrowIfCancellationRequested();
            if (part.Absent) continue;
            progress($"Restoring {part.Name}...");
            var from = DevicePath.Combine(dir, part.Folder);
            var to = part.Source;

            if (part.Name == DataPart) await RestoreDataAsync(from, to);
            else await Adb.ShellAsync($"rm -rf {Q(to)} && mkdir -p {Q(to)} && cp -a {Q(from)}/. {Q(to)}/");

            progress($"Checking {part.Name}...");
            var restored = await DeviceGame.HashTreeAsync(to);
            var missing = part.Files.Where(f => !restored.TryGetValue(f.Key, out var h) || !UpdateDetection.HashEquals(h, f.Value)).Select(f => f.Key).ToList();
            if (missing.Count > 0)
                throw new IOException($"{part.Name} was not fully restored ({missing.Count} files differ), e.g. {missing[0]}");
            AppLog.Write($"Restored {part.Name} from {record.Id} ({part.Files.Count} files)");
        }
    }

    private static async Task RestoreDataAsync(string from, string to)
    {
        await DeviceGame.GrantStorageAsync();
        // Copied over adb (as the shell). run-as cannot be used: it runs without the game's storage access, so it
        // cannot even reach /sdcard/Android.
        await Adb.ShellAsync($"mkdir -p {Q(to)} && cp -a {Q(from)}/. {Q(to)}/");

        // The copies are owned by the shell (group ext_data_rw), which the game is not part of; Android only fixes the
        // owner of the top folders when the game starts. Let the game read and write what the shell copied in.
        // Folders the game already owns are left alone (the shell may not change them, and the game can use them).
        // Nothing else can reach these files: the game's folder itself stays closed to other apps.
        await Adb.ShellAsync($"find {Q(to)} -mindepth 1 -user shell -exec chmod o+rwX {{}} +");
        var locked = (await Adb.ShellAsync($"find {Q(to)} -mindepth 1 -user shell ! -perm -o+rw")).Trim();
        if (locked.Length > 0)
            throw new IOException($"Some restored files are still not writable by the game, e.g. {locked.Split('\n')[0].Trim()}");
    }

    private static async Task WriteManifestAsync(string dir, BackupRecord record)
    {
        var local = Path.Combine(FileSystem.CacheDirectory, "manifest-" + record.Id + ".json");
        await File.WriteAllTextAsync(local, record.Serialize());
        await Adb.ShellAsync($"mkdir -p {Q(dir)}");
        await Adb.PushAsync(local, DevicePath.Combine(dir, "manifest.json"));
        File.Delete(local);
    }

    private static async Task PruneAsync(string newestId)
    {
        var all = await ListAsync();
        foreach (var id in BackupRetention.ToDelete(all, Settings.BackupRetention, inProgressId: newestId))
        {
            await Adb.ShellAsync($"rm -rf {Q(DevicePath.Combine(Config.BackupsPath, id))}");
            AppLog.Write($"Removed old backup {id}");
        }
    }
}
