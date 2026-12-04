using PentaxK200D.Camera.Sessions;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>RV-G4 / final review I3: staging, restoring and recycling trashed shots; the Recycle Bin is faked (deletes the files).</summary>
public sealed class ShotTrashTests
{
    private static bool FakeRecycleBin(IReadOnlyCollection<string> paths)
    {
        foreach (var path in paths)
        {
            File.Delete(path);
        }

        return true;
    }

    [Fact]
    public void Recycle_of_one_batch_leaves_another_live_batch_restorable()
    {
        // Session and Review show the same session: each page stages its own batch into the folder's .k200d-trash.
        using var dir = new TempDirectory();
        var sessionShot = dir.WriteFile("IMGP0001.JPG", DateTime.UtcNow);
        var reviewShot = dir.WriteFile("IMGP0002.JPG", DateTime.UtcNow);
        Assert.True(ShotTrash.TryStage(sessionShot, null, out var sessionBatch, out var stageError), stageError);
        Assert.True(ShotTrash.TryStage(reviewShot, null, out var reviewBatch, out stageError), stageError);

        // Review's undo window ends: its batch goes to the Recycle Bin.
        Assert.Null(ShotTrash.Recycle(reviewBatch, FakeRecycleBin));

        Assert.False(File.Exists(reviewShot));
        Assert.True(ShotTrash.TryRestore(sessionBatch, out var restoreError), restoreError);
        Assert.True(File.Exists(sessionShot));
    }

    [Fact]
    public void Recycle_still_sweeps_leftovers_of_an_interrupted_run()
    {
        using var dir = new TempDirectory();
        var leftover = dir.WriteFile(Path.Combine(ShotTrash.HoldingFolderName, "0123456789abcdef0123456789abcdef", "OLD.JPG"), DateTime.UtcNow);
        var shot = dir.WriteFile("IMGP0003.JPG", DateTime.UtcNow);
        Assert.True(ShotTrash.TryStage(shot, null, out var batch, out var error), error);

        Assert.Null(ShotTrash.Recycle(batch, FakeRecycleBin));

        Assert.False(File.Exists(leftover));
        Assert.False(File.Exists(shot));
    }

    [Fact]
    public void Restore_puts_the_master_and_companion_back()
    {
        using var dir = new TempDirectory();
        var raw = dir.WriteFile("IMGP0004.PEF", DateTime.UtcNow);
        var jpeg = dir.WriteFile("IMGP0004.JPG", DateTime.UtcNow);
        Assert.True(ShotTrash.TryStage(raw, jpeg, out var batch, out var error), error);
        Assert.False(File.Exists(raw));

        Assert.True(ShotTrash.TryRestore(batch, out error), error);

        Assert.True(File.Exists(raw));
        Assert.True(File.Exists(jpeg));
        Assert.False(Directory.Exists(dir.Combine(ShotTrash.HoldingFolderName)));
    }
}
