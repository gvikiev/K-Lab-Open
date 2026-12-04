using PentaxK200D.Camera.Sessions;
using PentaxK200D.Core.Models.Sessions;
using Xunit;

namespace PentaxK200D.Camera.Tests.Sessions;

public sealed class SessionMarksStoreTests
{
    private static readonly DateTime Written = new(2026, 11, 18, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_colour_label_round_trips_and_alone_keeps_the_mark()
    {
        // FR v1.0 FR-SES-04 (21 Nov 2026).
        using var dir = new TempDirectory();
        dir.WriteFile("a.jpg", Written);

        Assert.True(SessionMarksStore.TrySave(dir.Path, [new FrameMark("a.jpg", 0, false, ColorLabel.Green)], out var error), error);

        var mark = Assert.Single(SessionMarksStore.Load(dir.Path)).Value;
        Assert.Equal(ColorLabel.Green, mark.Label);
        Assert.False(mark.IsEmpty);
    }

    [Fact]
    public void A_label_this_version_does_not_know_reads_as_none()
    {
        using var dir = new TempDirectory();
        dir.WriteFile("a.jpg", Written);
        Directory.CreateDirectory(dir.Combine(".k200d"));
        File.WriteAllText(dir.Combine(".k200d", "marks.json"), "{\"schema\":1,\"marks\":[{\"path\":\"a.jpg\",\"rating\":3,\"label\":\"Teal\"}]}");

        var mark = Assert.Single(SessionMarksStore.Load(dir.Path)).Value;
        Assert.Equal(ColorLabel.None, mark.Label);
        Assert.Equal(3, mark.Rating);
    }

    [Fact]
    public void Load_WithoutFile_IsEmpty()
    {
        using var dir = new TempDirectory();
        Assert.Empty(SessionMarksStore.Load(dir.Path));
    }

    [Fact]
    public void SaveThenLoad_RoundTripsRatingAndReject_KeyedCaseInsensitively()
    {
        using var dir = new TempDirectory();
        dir.WriteFile("IMGP0001.PEF", Written);
        dir.WriteFile(@"_test\test_1.jpg", Written);

        Assert.True(SessionMarksStore.TrySave(dir.Path,
            [new FrameMark("IMGP0001.PEF", 4, false), new FrameMark(@"_test\test_1.jpg", 0, true)], out var error), error);

        var marks = SessionMarksStore.Load(dir.Path);
        Assert.Equal(2, marks.Count);
        Assert.Equal(4, marks[SessionMarksStore.Key(dir.Path, dir.Combine("imgp0001.pef"))].Rating);
        Assert.True(marks[SessionMarksStore.Key(dir.Path, dir.Combine("_test", "TEST_1.JPG"))].IsRejected);
    }

    [Fact]
    public void Save_DropsEmptyMarksAndMissingFiles_AndCreatesHiddenCacheFolder()
    {
        using var dir = new TempDirectory();
        dir.WriteFile("a.jpg", Written);

        Assert.True(SessionMarksStore.TrySave(dir.Path,
            [new FrameMark("a.jpg", 0, false), new FrameMark("gone.jpg", 3, false)], out _));

        Assert.Empty(SessionMarksStore.Load(dir.Path));
        var cache = new DirectoryInfo(dir.Combine(SessionFolderLayout.CacheFolderName));
        Assert.True(cache.Attributes.HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void Load_ClampsRatingAndSurvivesFolderMove()
    {
        using var dir = new TempDirectory();
        dir.WriteFile("a.jpg", Written);
        Directory.CreateDirectory(dir.Combine(SessionFolderLayout.CacheFolderName));
        File.WriteAllText(SessionMarksStore.FilePath(dir.Path), """{ "schema": 1, "marks": [ { "path": "a.jpg", "rating": 9, "rejected": false } ] }""");

        var mark = Assert.Single(SessionMarksStore.Load(dir.Path)).Value;
        Assert.Equal(FrameMark.MaxRating, mark.Rating);
    }

    [Fact]
    public void Load_OfACorruptFile_IsEmptyAndMovesItAside()
    {
        using var dir = new TempDirectory();
        Directory.CreateDirectory(dir.Combine(SessionFolderLayout.CacheFolderName));
        var path = SessionMarksStore.FilePath(dir.Path);
        File.WriteAllText(path, "{ not json");

        Assert.Empty(SessionMarksStore.Load(dir.Path));
        Assert.False(File.Exists(path));
        Assert.Single(Directory.GetFiles(dir.Combine(SessionFolderLayout.CacheFolderName), "marks.json.corrupt-*"));
    }

    [Fact]
    public void Save_NeverTouchesThePhoto()
    {
        using var dir = new TempDirectory();
        var photo = dir.WriteFile("a.jpg", Written, bytes: 32);
        var before = File.ReadAllBytes(photo);

        Assert.True(SessionMarksStore.TrySave(dir.Path, [new FrameMark("a.jpg", 5, false)], out _));

        Assert.Equal(before, File.ReadAllBytes(photo));
        Assert.Equal(Written, File.GetLastWriteTimeUtc(photo));
    }
}
