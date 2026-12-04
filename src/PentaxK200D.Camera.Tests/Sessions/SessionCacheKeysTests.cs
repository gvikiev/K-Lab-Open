using PentaxK200D.Camera.Sessions;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>photo-sessions stage 3b / §4.4: the <c>.k200d</c> cache keys - relative path + size + last-write time,
/// hashed into a short file name.</summary>
public sealed class SessionCacheKeysTests
{
    private static readonly DateTime Written = new(2026, 11, 17, 21, 4, 0, DateTimeKind.Utc);

    [Fact]
    public void Folders_AreUnderTheHiddenCacheFolder()
    {
        Assert.Equal(@"D:\Photo\S\.k200d\thumbs", SessionCacheKeys.ThumbnailsFolder(@"D:\Photo\S"));
        Assert.Equal(@"D:\Photo\S\.k200d\analysis", SessionCacheKeys.AnalysisFolder(@"D:\Photo\S"));
    }

    [Fact]
    public void Fingerprint_IsRelativeAndCaseInsensitive()
    {
        var a = SessionCacheKeys.Fingerprint(@"D:\Photo\S", @"D:\Photo\S\Slide_0001.PEF", 100, Written);
        var b = SessionCacheKeys.Fingerprint(@"d:\photo\s\", @"d:\photo\s\slide_0001.pef", 100, Written);
        Assert.Equal(a, b);
        Assert.StartsWith(@"SLIDE_0001.PEF|100|", a);
    }

    [Fact]
    public void Fingerprint_SurvivesMovingTheSessionFolder()
    {
        var before = SessionCacheKeys.Fingerprint(@"D:\Photo\S", @"D:\Photo\S\Slide_0001.PEF", 100, Written);
        var after = SessionCacheKeys.Fingerprint(@"E:\Archive\Slides", @"E:\Archive\Slides\Slide_0001.PEF", 100, Written);
        Assert.Equal(before, after);
    }

    [Fact]
    public void Fingerprint_ChangesWithSizeOrWriteTime()
    {
        var baseline = SessionCacheKeys.Fingerprint(@"D:\S", @"D:\S\a.jpg", 100, Written);
        Assert.NotEqual(baseline, SessionCacheKeys.Fingerprint(@"D:\S", @"D:\S\a.jpg", 101, Written));
        Assert.NotEqual(baseline, SessionCacheKeys.Fingerprint(@"D:\S", @"D:\S\a.jpg", 100, Written.AddSeconds(1)));
    }

    [Fact]
    public void Fingerprint_OfAFileOnAnotherDrive_KeepsTheFullPath()
    {
        var fingerprint = SessionCacheKeys.Fingerprint(@"D:\S", @"E:\Other\a.jpg", 1, Written);
        Assert.StartsWith(@"E:\OTHER\A.JPG|", fingerprint);
    }

    [Fact]
    public void Fingerprint_OfAFileOutsideTheFolderOnTheSameDrive_KeepsTheFullPath()
    {
        var fingerprint = SessionCacheKeys.Fingerprint(@"D:\Photo\S", @"D:\Photo\Other\a.jpg", 1, Written);
        Assert.StartsWith(@"D:\PHOTO\OTHER\A.JPG|", fingerprint);
    }

    [Fact]
    public void Fingerprint_OfAFileWhoseNameStartsWithDots_StaysRelative()
    {
        var fingerprint = SessionCacheKeys.Fingerprint(@"D:\S", @"D:\S\..a.jpg", 1, Written);
        Assert.StartsWith(@"..A.JPG|", fingerprint);
    }

    [Fact]
    public void ThumbnailFileName_IsShortStableHexAndDependsOnWidth()
    {
        var fingerprint = SessionCacheKeys.Fingerprint(@"D:\S", @"D:\S\a.jpg", 100, Written);
        var name = SessionCacheKeys.ThumbnailFileName(fingerprint);

        Assert.Equal(name, SessionCacheKeys.ThumbnailFileName(fingerprint));
        Assert.Matches("^[0-9a-f]{32}\\.jpg$", name);
        Assert.NotEqual(name, SessionCacheKeys.ThumbnailFileName(fingerprint, 640));
    }

    [Fact]
    public void LegacyThumbnailFileName_IsTheNameBeforeTheUprightPreview()
    {
        // Final review (plan 3) minor: unturned "thumb|" files were left behind in .k200d\thumbs; the loader deletes the old
        // file of a frame when it writes the new one, so it must know the old name exactly.
        var fingerprint = SessionCacheKeys.Fingerprint(@"D:\S", @"D:\S\a.jpg", 100, Written);
        var expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"thumb|{SessionCacheKeys.ThumbnailPixelWidth}|{fingerprint}")).AsSpan(0, 16)) + ".jpg";

        Assert.Equal(expected, SessionCacheKeys.LegacyThumbnailFileName(fingerprint));
        Assert.NotEqual(SessionCacheKeys.ThumbnailFileName(fingerprint), SessionCacheKeys.LegacyThumbnailFileName(fingerprint));
    }

    [Fact]
    public void AnalysisKey_IncludesTheCompanion()
    {
        var primary = SessionCacheKeys.Fingerprint(@"D:\S", @"D:\S\a.pef", 100, Written);
        var companion = SessionCacheKeys.Fingerprint(@"D:\S", @"D:\S\a.jpg", 50, Written);

        var withCompanion = SessionCacheKeys.AnalysisKey(primary, companion);
        var without = SessionCacheKeys.AnalysisKey(primary, null);

        Assert.NotEqual(withCompanion, without);
        Assert.Matches("^[0-9a-f]{32}\\.json$", SessionCacheKeys.AnalysisFileName(withCompanion));
        Assert.NotEqual(SessionCacheKeys.AnalysisFileName(withCompanion), SessionCacheKeys.AnalysisFileName(without));
    }

    [Fact]
    public void TryFingerprint_ReadsTheFileAndReturnsNullWhenMissing()
    {
        using var directory = new TempDirectory();
        var path = directory.WriteFile("Slide_0001.JPG", Written, bytes: 42);

        Assert.Equal(
            SessionCacheKeys.Fingerprint(directory.Path, path, 42, Written),
            SessionCacheKeys.TryFingerprint(directory.Path, path));
        Assert.Null(SessionCacheKeys.TryFingerprint(directory.Path, directory.Combine("missing.jpg")));
        Assert.Null(SessionCacheKeys.TryFingerprint(directory.Path, null));
    }

    [Fact]
    public void SceneFileName_IsStableAndNeverTheAnalysisFileName()
    {
        // ONNX plan v7 F-3: the scene report sits beside the first phase's entry under its own name.
        var key = SessionCacheKeys.AnalysisKey("IMGP0001.PEF|100|1", "IMGP0001.JPG|50|1");

        Assert.Matches("^[0-9a-f]{32}\\.scene\\.json$", SessionCacheKeys.SceneFileName(key));
        Assert.Equal(SessionCacheKeys.SceneFileName(key), SessionCacheKeys.SceneFileName(key));
        Assert.NotEqual(
            Path.GetFileNameWithoutExtension(SessionCacheKeys.AnalysisFileName(key)),
            Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(SessionCacheKeys.SceneFileName(key))));
        Assert.Throws<ArgumentException>(() => SessionCacheKeys.SceneFileName(" "));
    }
}
