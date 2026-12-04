using PentaxK200D.Camera.Library;
using PentaxK200D.Camera.Sessions;
using PentaxK200D.Camera.Tests.Sessions;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Tests.Library;

/// <summary>Review RV-O4: Session and Review share one marks document per folder.</summary>
public sealed class FrameMarksHubTests
{
    private static SessionPhotoSource Source(TempDirectory dir)
    {
        File.WriteAllText(dir.Combine("a.jpg"), "x");
        File.WriteAllText(dir.Combine("b.jpg"), "x");
        return new SessionPhotoSource(dir.Path, "S");
    }

    [Fact]
    public void Opening_one_folder_twice_gives_one_document()
    {
        using var dir = new TempDirectory();
        var hub = new FrameMarksHub();
        var source = Source(dir);
        var first = hub.Open(source);
        var second = hub.Open(new SessionPhotoSource(dir.Path.ToUpperInvariant(), "S again"));
        Assert.Same(first, second);
        GC.KeepAlive(first);
    }

    [Fact]
    public void Two_holders_of_one_folder_share_marks_and_one_save_keeps_both()
    {
        using var dir = new TempDirectory();
        var hub = new FrameMarksHub();
        var source = Source(dir);
        var holderA = hub.Open(source);
        var holderB = hub.Open(source);

        holderA.Set(new FrameMark("a.jpg", 4, false));
        holderB.Set(new FrameMark("b.jpg", 0, true));
        Assert.True(holderB.TrySave(out var error), error);

        var reloaded = SessionMarksStore.LoadFrom(dir.Path, source.MarksFilePath);
        Assert.Equal(4, reloaded[holderA.KeyFor(dir.Combine("a.jpg"))].Rating);
        Assert.True(reloaded[holderA.KeyFor(dir.Combine("b.jpg"))].IsRejected);
    }

    [Fact]
    public void Set_raises_Changed_with_the_key()
    {
        using var dir = new TempDirectory();
        var document = new FrameMarksHub().Open(Source(dir));
        string? seen = null;
        document.Changed += (_, key) => seen = key;
        document.Set(new FrameMark("a.jpg", 2, false));
        Assert.Equal(document.KeyFor(dir.Combine("a.jpg")), seen);
    }

    [Fact]
    public void An_empty_mark_removes_the_entry_on_save()
    {
        using var dir = new TempDirectory();
        var source = Source(dir);
        var document = new FrameMarksHub().Open(source);
        document.Set(new FrameMark("a.jpg", 3, false));
        Assert.True(document.TrySave(out _));
        document.Set(new FrameMark("a.jpg", 0, false));
        Assert.True(document.TrySave(out _));
        Assert.Empty(SessionMarksStore.LoadFrom(dir.Path, source.MarksFilePath));
        Assert.Empty(document.Marks);
    }

    [Fact]
    public void A_mark_of_a_vanished_file_is_not_written()
    {
        using var dir = new TempDirectory();
        var source = Source(dir);
        var document = new FrameMarksHub().Open(source);
        document.Set(new FrameMark("a.jpg", 3, false));
        document.Set(new FrameMark("gone.jpg", 5, false));
        Assert.True(document.TrySave(out _));
        var reloaded = SessionMarksStore.LoadFrom(dir.Path, source.MarksFilePath);
        Assert.Single(reloaded);
    }

    [Fact]
    public void Marks_of_a_vanished_plain_folder_survive_a_save()
    {
        // Final review I1: a pulled card or an offline share must not empty the library's marks.json.
        using var library = new TempDirectory();
        using var parent = new TempDirectory();
        var folder = Path.Combine(parent.Path, "card");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a.jpg"), "x");
        File.WriteAllText(Path.Combine(folder, "b.jpg"), "x");
        var source = new FolderPhotoSource(folder, "card", library.Path);
        var document = new FrameMarksHub().Open(source);
        document.Set(new FrameMark("a.jpg", 4, false));
        Assert.True(document.TrySave(out var firstError), firstError);

        Directory.Delete(folder, recursive: true);
        document.Set(new FrameMark("b.jpg", 2, false));

        Assert.False(document.TrySave(out var error));
        Assert.False(string.IsNullOrEmpty(error));
        var reloaded = SessionMarksStore.LoadFrom(folder, source.MarksFilePath);
        Assert.Equal(4, Assert.Single(reloaded).Value.Rating);
    }

    [Fact]
    public void A_plain_folder_keeps_marks_of_files_that_are_missing_for_now()
    {
        // Final review I1: library marks are never pruned for missing files (a file may be offline for a while).
        using var library = new TempDirectory();
        using var dir = new TempDirectory();
        File.WriteAllText(dir.Combine("a.jpg"), "x");
        var source = new FolderPhotoSource(dir.Path, "frames", library.Path);
        var document = new FrameMarksHub().Open(source);
        document.Set(new FrameMark("a.jpg", 3, false));
        document.Set(new FrameMark("offline.jpg", 5, false));

        Assert.True(document.TrySave(out var error), error);

        Assert.Equal(2, SessionMarksStore.LoadFrom(dir.Path, source.MarksFilePath).Count);
    }

    // Plain-folder marks are never pruned (I1), so a new photo under an old name - a reformatted card restarting at IMGP0001,
    // a file deleted and another copied in - must not inherit the old photo's stars, label or reject.
    [Fact]
    public void A_different_photo_under_a_marked_name_does_not_inherit_the_mark()
    {
        using var library = new TempDirectory();
        using var dir = new TempDirectory();
        var path = dir.Combine("IMGP0001.JPG");
        File.WriteAllText(path, "old photo");
        File.SetCreationTimeUtc(path, new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc));
        var source = new FolderPhotoSource(dir.Path, "card", library.Path);
        var document = new FrameMarksHub().Open(source);
        document.Set(new FrameMark("IMGP0001.JPG", 5, false, ColorLabel.Red));
        Assert.True(document.TrySave(out var error), error);

        File.Delete(path);
        File.WriteAllText(path, "a new, longer photo");
        File.SetCreationTimeUtc(path, new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc));

        Assert.Empty(new FrameMarksHub().Open(source).Marks);
    }

    // The same photo keeps its mark when only one of the two facts changed: edited in place (size changes, creation time stays)
    // or copied in again (creation time changes, size stays).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_same_photo_edited_or_copied_again_keeps_its_mark(bool editedInPlace)
    {
        using var library = new TempDirectory();
        using var dir = new TempDirectory();
        var path = dir.Combine("IMGP0001.JPG");
        File.WriteAllText(path, "photo");
        File.SetCreationTimeUtc(path, new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc));
        var source = new FolderPhotoSource(dir.Path, "card", library.Path);
        var document = new FrameMarksHub().Open(source);
        document.Set(new FrameMark("IMGP0001.JPG", 4, false));
        Assert.True(document.TrySave(out var error), error);

        if (editedInPlace)
        {
            File.AppendAllText(path, " retouched");
        }
        else
        {
            File.SetCreationTimeUtc(path, new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc));
        }

        Assert.Equal(4, Assert.Single(new FrameMarksHub().Open(source).Marks).Value.Rating);
    }

    // Review finding: a document kept open (Review on a card folder) while the photo under a marked name is replaced must not write
    // the old mark with the new photo's facts - it drops the mark on save, and from the open document too.
    [Fact]
    public void An_open_document_does_not_pass_a_mark_to_a_photo_replaced_meanwhile()
    {
        using var library = new TempDirectory();
        using var dir = new TempDirectory();
        var path = dir.Combine("IMGP0001.JPG");
        File.WriteAllText(path, "old photo");
        File.SetCreationTimeUtc(path, new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(dir.Combine("IMGP0002.JPG"), "another");
        var source = new FolderPhotoSource(dir.Path, "card", library.Path);
        var document = new FrameMarksHub().Open(source);
        document.Set(new FrameMark("IMGP0001.JPG", 5, false));
        Assert.True(document.TrySave(out var first), first);

        File.Delete(path);
        File.WriteAllText(path, "a new, longer photo");
        File.SetCreationTimeUtc(path, new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc));
        document.Set(new FrameMark("IMGP0002.JPG", 2, false));
        Assert.True(document.TrySave(out var second), second);

        var reloaded = SessionMarksStore.LoadFrom(dir.Path, source.MarksFilePath);
        Assert.Equal(2, Assert.Single(reloaded).Value.Rating);
        Assert.False(document.Marks.ContainsKey(document.KeyFor(path)));
    }

    // A file that is offline for now (card pulled) keeps its mark and its recorded facts across a save of another mark.
    [Fact]
    public void A_missing_file_keeps_its_recorded_facts_through_a_save()
    {
        using var library = new TempDirectory();
        using var dir = new TempDirectory();
        var a = dir.Combine("a.jpg");
        File.WriteAllText(a, "photo a");
        File.SetCreationTimeUtc(a, new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(dir.Combine("b.jpg"), "photo b");
        var source = new FolderPhotoSource(dir.Path, "card", library.Path);
        var document = new FrameMarksHub().Open(source);
        document.Set(new FrameMark("a.jpg", 3, false));
        Assert.True(document.TrySave(out var first), first);

        File.Move(a, a + ".away");
        document.Set(new FrameMark("b.jpg", 1, false));
        Assert.True(document.TrySave(out var second), second);

        // a.jpg comes back as a different photo: its recorded facts were kept, so the mark is recognised as not its own.
        File.Delete(a + ".away");
        File.WriteAllText(a, "another photo entirely");
        File.SetCreationTimeUtc(a, new DateTime(2026, 11, 22, 9, 0, 0, DateTimeKind.Utc));
        var marks = new FrameMarksHub().Open(source).Marks;
        Assert.Equal(1, Assert.Single(marks).Value.Rating);
    }
}
