using PentaxK200D.Camera.Sessions;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>photo-sessions stage 2 / §5.1, D1: default folder name for a new session, and the folder checks the
/// start window makes before creating or deleting one (§5.3).</summary>
public sealed class SessionFolderNamingTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 11, 17, 21, 4, 0);

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void NextSequentialPrefix_FollowsTheHighestNumberInTheFolder()
    {
        _temp.WriteFile("Slides_0007.PEF", Day);
        _temp.WriteFile("Slides_0041.JPG", Day);
        _temp.WriteFile("Other_0099.JPG", Day);

        Assert.Equal("Slides_0042", SessionFolderNaming.NextSequentialPrefix(_temp.Path, "Slides"));
    }

    // Audit 2 Dec 2026: the service saves "Trip: Paris" as "Trip Paris_0001"; the scan used the raw prefix and never found those files.
    [Fact]
    public void NextSequentialPrefix_FindsFilesOfAPrefixWithCharactersWindowsRejects()
    {
        _temp.WriteFile("Trip Paris_0007.PEF", Day);

        Assert.Equal("Trip Paris_0008", SessionFolderNaming.NextSequentialPrefix(_temp.Path, "Trip: Paris"));
        Assert.Equal("capture_0001", SessionFolderNaming.NextSequentialPrefix(_temp.Path, "???"));
        Assert.Equal(
            PentaxK200D.Camera.Services.PentaxPslrCameraService.SanitizeFileNamePrefix("a/b..c: d "),
            SessionFolderNaming.CleanFilePrefix("a/b..c: d "));
    }

    [Fact]
    public void NextSequentialPrefix_NeverReusesTheNumberOfAFrameWaitingInTheTrash()
    {
        // Review 21 Nov 2026: a frame moved to the trash holding folder freed its number; the next shot took it and Undo
        // then refused to restore ("a file with that name exists again").
        _temp.WriteFile("Slides_0041.PEF", Day);
        _temp.WriteFile(Path.Combine(SessionFolderLayout.TrashFolderName, "3f2a", "Slides_0042.PEF"), Day);

        Assert.Equal("Slides_0043", SessionFolderNaming.NextSequentialPrefix(_temp.Path, "Slides"));
    }

    [Fact]
    public void NextSequentialPrefix_StartsAtOneInAnEmptyOrMissingFolder()
    {
        Assert.Equal("Slides_0001", SessionFolderNaming.NextSequentialPrefix(_temp.Path, "Slides"));
        Assert.Equal("Slides_0001", SessionFolderNaming.NextSequentialPrefix(_temp.Combine("missing"), "Slides"));
    }

    [Fact]
    public void BuildFolderName_IsDateSpaceName()
    {
        Assert.Equal("2026-11-17 Слайды Kodachrome", SessionFolderNaming.BuildFolderName(Day, "Слайды Kodachrome"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("...")]
    public void BuildFolderName_WithoutUsableName_IsJustTheDate(string? name)
    {
        Assert.Equal("2026-11-17", SessionFolderNaming.BuildFolderName(Day, name));
    }

    [Theory]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j", "a_b_c_d_e_f_g_h_i_j")]
    [InlineData("  Moon   over\tthe  hill  ", "Moon over the hill")]
    [InlineData("Trailing dots...", "Trailing dots")]
    [InlineData("tab\u0001control", "tab_control")]
    public void SanitizeFolderSegment_ReplacesWhatWindowsRejects(string input, string expected)
    {
        Assert.Equal(expected, SessionFolderNaming.SanitizeFolderSegment(input));
    }

    [Theory]
    [InlineData("CON", "CON_")]
    [InlineData("nul", "nul_")]
    [InlineData("COM1.old", "COM1_.old")]
    [InlineData("Console", "Console")]
    public void SanitizeFolderSegment_ReservedDeviceNamesAreEscaped(string input, string expected)
    {
        Assert.Equal(expected, SessionFolderNaming.SanitizeFolderSegment(input));
    }

    [Fact]
    public void SanitizeFolderSegment_CapsTheLength()
    {
        var result = SessionFolderNaming.SanitizeFolderSegment(new string('x', 500));
        Assert.Equal(SessionFolderNaming.MaxNameLength, result.Length);
    }

    [Fact]
    public void BuildDefaultFolderPath_CombinesRootDateAndName()
    {
        var path = SessionFolderNaming.BuildDefaultFolderPath(@"D:\Photo\", Day, "Slides: box 3");
        Assert.Equal(@"D:\Photo\2026-11-17 Slides_ box 3", path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative\\folder")]
    public void BuildDefaultFolderPath_WithoutAFullRoot_IsNull(string? root)
    {
        Assert.Null(SessionFolderNaming.BuildDefaultFolderPath(root, Day, "x"));
    }

    [Fact]
    public void Inspect_ClassifiesTheFolder()
    {
        Assert.Equal(SessionFolderState.Missing, SessionFolderInspector.Inspect(_temp.Combine("nope")));

        var empty = _temp.Combine("empty");
        Directory.CreateDirectory(empty);
        Assert.Equal(SessionFolderState.Empty, SessionFolderInspector.Inspect(empty));

        _temp.WriteFile(Path.Combine("flat", "IMGP0001.JPG"), DateTime.UtcNow);
        Assert.Equal(SessionFolderState.NonEmptyWithoutSession, SessionFolderInspector.Inspect(_temp.Combine("flat")));

        _temp.WriteFile(Path.Combine("session", SessionFolderLayout.SessionFileName), DateTime.UtcNow);
        Assert.Equal(SessionFolderState.ExistingSession, SessionFolderInspector.Inspect(_temp.Combine("session")));
    }

    [Fact]
    public void Measure_CountsEveryFileIncludingSubfolders()
    {
        _temp.WriteFile(Path.Combine("s", "a.PEF"), DateTime.UtcNow, bytes: 100);
        _temp.WriteFile(Path.Combine("s", "a.JPG"), DateTime.UtcNow, bytes: 50);
        _temp.WriteFile(Path.Combine("s", SessionFolderLayout.TestShotFolderName, "t.JPG"), DateTime.UtcNow, bytes: 10);
        _temp.WriteFile(Path.Combine("s", SessionFolderLayout.CacheFolderName, "thumb.bin"), DateTime.UtcNow, bytes: 5);

        var size = SessionFolderInspector.Measure(_temp.Combine("s"));

        Assert.Equal(4, size.FileCount);
        Assert.Equal(165, size.TotalBytes);
        Assert.True(size.IsComplete);
    }

    [Fact]
    public void Measure_MissingFolder_IsIncompleteNotAnException()
    {
        var size = SessionFolderInspector.Measure(_temp.Combine("gone"));
        Assert.Equal(0, size.FileCount);
        Assert.False(size.IsComplete);
    }
}
