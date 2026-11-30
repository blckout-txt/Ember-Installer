using EmberInstaller.Logic;

namespace EmberInstaller.Tests;

public class BackupTests
{
    private static BackupRecord Backup(string id, int minutes, bool verified, BackupKind kind = BackupKind.StartupTask) =>
        new() { Id = id, CreatedAt = DateTimeOffset.UnixEpoch.AddMinutes(minutes), Verified = verified, Kind = kind };

    [Fact]
    public void VerificationFindsMissingChangedAndExtraFiles()
    {
        var source = new Dictionary<string, string> { ["a"] = "1", ["b"] = "2", ["c"] = "3" };
        var copy = new Dictionary<string, string> { ["a"] = "1", ["b"] = "9", ["d"] = "4" };
        Assert.Equal(["differs: b", "not copied: c", "unexpected: d"], BackupVerification.Compare(source, copy).OrderBy(x => x));
        Assert.Empty(BackupVerification.Compare(source, new Dictionary<string, string>(source)));
    }

    [Fact]
    public void RetentionKeepsTheNewestVerifiedBackups()
    {
        var backups = new[] { Backup("1", 1, true), Backup("2", 2, true), Backup("3", 3, true), Backup("4", 4, true) };
        Assert.Equal(["2", "1"], BackupRetention.ToDelete(backups, keep: 2));
    }

    [Fact]
    public void TheLastGoodBackupSurvivesEvenWithKeepZero()
    {
        var backups = new[] { Backup("1", 1, true), Backup("2", 2, true) };
        Assert.Equal(["1"], BackupRetention.ToDelete(backups, keep: 0));
    }

    [Fact]
    public void AnUnverifiedNewerBackupNeverDisplacesTheLastGoodOne()
    {
        // The new backup failed verification: the old verified one must stay, and the new one too (it may be retried)
        var backups = new[] { Backup("good", 1, true), Backup("new", 2, false) };
        Assert.Empty(BackupRetention.ToDelete(backups, keep: 1));
        Assert.Equal("good", BackupRetention.LastGood(backups)!.Id);
    }

    [Fact]
    public void OldUnverifiedLeftoversAreCleanedButNotTheOneInProgress()
    {
        var backups = new[] { Backup("stale", 1, false), Backup("good", 2, true), Backup("running", 3, false) };
        Assert.Equal(["stale"], BackupRetention.ToDelete(backups, keep: 3, inProgressId: "running"));
    }

    [Fact]
    public void LastGoodCanBeLimitedToOneKind()
    {
        var backups = new[] { Backup("v", 1, true, BackupKind.Vanilla), Backup("m", 2, true, BackupKind.Modded), Backup("s", 3, true) };
        Assert.Equal("m", BackupRetention.LastGood(backups, BackupKind.Modded)!.Id);
        Assert.Equal("s", BackupRetention.LastGood(backups)!.Id);
    }

    [Fact]
    public void IdsSortByTime() =>
        Assert.Equal("20261130-031500-modded", BackupRecord.NewId(BackupKind.Modded, new DateTimeOffset(2026, 11, 30, 3, 15, 0, TimeSpan.Zero)));
}
