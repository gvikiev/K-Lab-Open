using PentaxK200D.Camera.Sessions;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>FR v1.0 FR-TRF-09 (21 Nov 2026): every kept frame also lands in a backup folder, under the session folder's name.</summary>
public sealed class BackupCopierTests
{
    private static readonly DateTime Written = new(2026, 11, 21, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_frame_and_its_companion_land_in_a_subfolder_named_like_the_session()
    {
        using var root = new TempDirectory();
        using var backup = new TempDirectory();
        var session = root.Combine("2026-11-21 Night");
        var pef = root.WriteFile(@"2026-11-21 Night\IMGP0001.PEF", Written, bytes: 30);
        var jpg = root.WriteFile(@"2026-11-21 Night\IMGP0001.JPG", Written, bytes: 10);

        var result = BackupCopier.Copy(backup.Path, session, new ExportShot(pef, jpg));

        Assert.Null(result.Error);
        Assert.Equal(30, new FileInfo(backup.Combine("2026-11-21 Night", "IMGP0001.PEF")).Length);
        Assert.True(File.Exists(backup.Combine("2026-11-21 Night", "IMGP0001.JPG")));
    }

    [Fact]
    public void A_backup_folder_inside_the_session_is_refused()
    {
        using var root = new TempDirectory();
        var session = root.Combine("S");
        var jpg = root.WriteFile(@"S\a.jpg", Written);
        Directory.CreateDirectory(root.Combine("S", "backup"));

        var result = BackupCopier.Copy(root.Combine("S", "backup"), session, new ExportShot(jpg, null));

        Assert.NotNull(result.Error);
        Assert.False(File.Exists(root.Combine("S", "backup", "S", "a.jpg")));
    }

    [Fact]
    public void A_backup_folder_that_holds_the_session_is_refused_rather_than_copying_into_the_session()
    {
        // Final review 21 Nov 2026: backup = D:\Sessions, session = D:\Sessions\Wedding -> the target was the session itself.
        using var root = new TempDirectory();
        var jpg = root.WriteFile(@"Wedding\a.jpg", Written);

        var result = BackupCopier.Copy(root.Path, root.Combine("Wedding"), new ExportShot(jpg, null));

        Assert.NotNull(result.Error);
        Assert.Single(Directory.GetFiles(root.Combine("Wedding")));
    }

    [Fact]
    public void A_backup_drive_that_is_not_there_is_an_error_not_an_exception()
    {
        using var root = new TempDirectory();
        var jpg = root.WriteFile(@"S\a.jpg", Written);

        var result = BackupCopier.Copy(@"Q:\no-such-backup-" + Guid.NewGuid().ToString("N"), root.Combine("S"), new ExportShot(jpg, null));

        Assert.NotNull(result.Error);
    }
}
