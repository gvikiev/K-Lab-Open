using PentaxK200D.Camera.Sessions;
using Xunit;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>Export 21 Nov 2026: copying a session's chosen shots (master + JPEG companion) to another folder.</summary>
public sealed class ShotExporterTests
{
    private static readonly DateTime Written = new(2026, 11, 18, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Copies_master_and_companion_and_keeps_the_originals_untouched()
    {
        using var session = new TempDirectory();
        using var target = new TempDirectory();
        var pef = session.WriteFile("IMGP0001.PEF", Written, bytes: 40);
        var jpg = session.WriteFile("IMGP0001.JPG", Written, bytes: 20);

        var result = ShotExporter.Export([new ExportShot(pef, jpg)], target.Path, CancellationToken.None);

        Assert.Equal(1, result.ShotsCopied);
        Assert.Empty(result.Failures);
        Assert.Equal(40, new FileInfo(target.Combine("IMGP0001.PEF")).Length);
        Assert.Equal(20, new FileInfo(target.Combine("IMGP0001.JPG")).Length);
        Assert.True(File.Exists(pef));
        Assert.True(File.Exists(jpg));
        Assert.Equal(Written, File.GetLastWriteTimeUtc(target.Combine("IMGP0001.PEF")));
        Assert.Empty(Directory.GetFiles(target.Path, "*.partial"));
    }

    [Fact]
    public void A_name_already_in_the_target_is_never_overwritten_and_the_pair_keeps_one_name()
    {
        using var session = new TempDirectory();
        using var target = new TempDirectory();
        var pef = session.WriteFile("IMGP0001.PEF", Written, bytes: 40);
        var jpg = session.WriteFile("IMGP0001.JPG", Written, bytes: 20);
        target.WriteFile("IMGP0001.JPG", Written, bytes: 3);

        var result = ShotExporter.Export([new ExportShot(pef, jpg)], target.Path, CancellationToken.None);

        Assert.Equal(1, result.ShotsCopied);
        Assert.Equal(3, new FileInfo(target.Combine("IMGP0001.JPG")).Length);
        Assert.Equal(40, new FileInfo(target.Combine("IMGP0001 (2).PEF")).Length);
        Assert.Equal(20, new FileInfo(target.Combine("IMGP0001 (2).JPG")).Length);
        Assert.False(File.Exists(target.Combine("IMGP0001.PEF")));
    }

    [Fact]
    public void A_file_in_the_target_named_like_our_partial_copy_is_left_alone()
    {
        using var session = new TempDirectory();
        using var target = new TempDirectory();
        var jpg = session.WriteFile("a.jpg", Written, bytes: 9);
        target.WriteFile("a.jpg.partial", Written, bytes: 2);

        var result = ShotExporter.Export([new ExportShot(jpg, null)], target.Path, CancellationToken.None);

        Assert.Equal(1, result.ShotsCopied);
        Assert.Equal(2, new FileInfo(target.Combine("a.jpg.partial")).Length);
        Assert.Equal(9, new FileInfo(target.Combine("a (2).jpg")).Length);
    }

    [Fact]
    public void Two_shots_with_the_same_name_from_different_folders_both_arrive()
    {
        using var session = new TempDirectory();
        using var target = new TempDirectory();
        var first = session.WriteFile("a.jpg", Written, bytes: 5);
        var second = session.WriteFile(@"_test\a.jpg", Written, bytes: 7);

        var result = ShotExporter.Export([new ExportShot(first, null), new ExportShot(second, null)], target.Path, CancellationToken.None);

        Assert.Equal(2, result.ShotsCopied);
        Assert.Equal(5, new FileInfo(target.Combine("a.jpg")).Length);
        Assert.Equal(7, new FileInfo(target.Combine("a (2).jpg")).Length);
    }

    [Fact]
    public void A_missing_source_is_reported_and_the_rest_still_copies()
    {
        using var session = new TempDirectory();
        using var target = new TempDirectory();
        var present = session.WriteFile("b.jpg", Written);

        var result = ShotExporter.Export(
            [new ExportShot(session.Combine("gone.jpg"), null), new ExportShot(present, null)], target.Path, CancellationToken.None);

        Assert.Equal(1, result.ShotsCopied);
        Assert.Single(result.Failures);
        Assert.Contains("gone.jpg", result.Failures[0], StringComparison.Ordinal);
        Assert.True(File.Exists(target.Combine("b.jpg")));
        Assert.Empty(Directory.GetFiles(target.Path, "*.partial"));
    }

    [Fact]
    public void Cancelling_stops_before_the_next_shot_and_says_so()
    {
        using var session = new TempDirectory();
        using var target = new TempDirectory();
        var a = session.WriteFile("a.jpg", Written);
        var b = session.WriteFile("b.jpg", Written);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = ShotExporter.Export([new ExportShot(a, null), new ExportShot(b, null)], target.Path, cts.Token);

        Assert.True(result.Cancelled);
        Assert.Equal(0, result.ShotsCopied);
        Assert.Empty(Directory.GetFiles(target.Path));
    }

    [Fact]
    public void The_session_folder_or_a_folder_inside_it_is_refused()
    {
        using var session = new TempDirectory();
        Directory.CreateDirectory(session.Combine("picked"));

        Assert.NotNull(ShotExporter.DestinationRefusal(session.Path, session.Path));
        Assert.NotNull(ShotExporter.DestinationRefusal(session.Combine("picked"), session.Path));
    }

    [Fact]
    public void A_folder_beside_the_session_is_accepted_and_a_missing_one_is_refused()
    {
        using var session = new TempDirectory();
        using var other = new TempDirectory();

        Assert.Null(ShotExporter.DestinationRefusal(other.Path, session.Path));
        Assert.NotNull(ShotExporter.DestinationRefusal(other.Combine("nope"), session.Path));
    }
}
