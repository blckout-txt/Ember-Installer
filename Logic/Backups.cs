using System.Globalization;
using System.Text.Json;

namespace EmberInstaller.Logic;

public enum BackupKind
{
    /// <summary>The unmodded game's data, before setup replaces the game.</summary>
    Vanilla,

    /// <summary>The working modded state after setup: data and Lime Loader's folder.</summary>
    Modded,

    /// <summary>Taken at the start of every startup task.</summary>
    StartupTask,

    Manual,
}

/// <summary>One folder in a backup: where it came from, where the copy is, and every file's hash.</summary>
public sealed class BackupPart
{
    public string Name { get; init; } = "";
    public string Source { get; init; } = "";

    /// <summary>Folder inside the backup directory.</summary>
    public string Folder { get; init; } = "";

    /// <summary>Relative path → sha256 of the source when it was copied.</summary>
    public Dictionary<string, string> Files { get; init; } = new(StringComparer.Ordinal);

    /// <summary>The source did not exist (no OBB, say): nothing to copy or restore.</summary>
    public bool Absent { get; init; }
}

/// <summary>
/// A backup on the headset: <c>&lt;deviceStorage&gt;/Backups/&lt;Id&gt;/</c> with one folder per part and this record as
/// manifest.json. A backup only counts once <see cref="Verified"/>: every copied file was hashed and matched.
/// </summary>
public sealed class BackupRecord
{
    public string Id { get; init; } = "";
    public BackupKind Kind { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public long GameVersionCode { get; init; }
    public List<BackupPart> Parts { get; init; } = [];
    public bool Verified { get; set; }

    public static string NewId(BackupKind kind, DateTimeOffset now) =>
        now.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + kind.ToString().ToLowerInvariant();

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public string Serialize() => JsonSerializer.Serialize(this, Json);
    public static BackupRecord? Deserialize(string? json) => string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<BackupRecord>(json, Json);
}

public static class BackupVerification
{
    /// <summary>Everything that differs between the source's hashes and the copy's: empty means verified.</summary>
    public static IReadOnlyList<string> Compare(IReadOnlyDictionary<string, string> source, IReadOnlyDictionary<string, string> copy)
    {
        var problems = new List<string>();
        foreach (var (path, hash) in source)
        {
            if (!copy.TryGetValue(path, out var copied)) problems.Add($"not copied: {path}");
            else if (!UpdateDetection.HashEquals(hash, copied)) problems.Add($"differs: {path}");
        }

        foreach (var path in copy.Keys)
            if (!source.ContainsKey(path))
                problems.Add($"unexpected: {path}");
        return problems;
    }
}

public static class BackupRetention
{
    /// <summary>
    /// The backups to delete so that at most <paramref name="keep"/> verified ones remain. The newest verified backup
    /// (the last good one) is never deleted, whatever <paramref name="keep"/> says, and neither is
    /// <paramref name="inProgressId"/>. Unverified leftovers older than the newest verified backup are deleted.
    /// </summary>
    public static IReadOnlyList<string> ToDelete(IEnumerable<BackupRecord> backups, int keep, string? inProgressId = null)
    {
        keep = Math.Max(1, keep);
        var all = backups.Where(b => b.Id != inProgressId).OrderByDescending(b => b.CreatedAt).ToList();
        var verified = all.Where(b => b.Verified).ToList();
        var delete = verified.Skip(keep).Select(b => b.Id).ToList();

        var newestGood = verified.FirstOrDefault();
        if (newestGood != null)
            delete.AddRange(all.Where(b => !b.Verified && b.CreatedAt < newestGood.CreatedAt).Select(b => b.Id));
        return delete;
    }

    /// <summary>The backup to restore when something fails: the newest verified one, optionally of one kind.</summary>
    public static BackupRecord? LastGood(IEnumerable<BackupRecord> backups, BackupKind? kind = null) =>
        backups.Where(b => b.Verified && (kind == null || b.Kind == kind)).OrderByDescending(b => b.CreatedAt).FirstOrDefault();
}
