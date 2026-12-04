using System.IO.Compression;
using PentaxK200D.Camera.Diagnostics;
using PentaxK200D.Camera.Tests.Sessions;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Tests.Diagnostics;

/// <summary>FR v1.0 FR-DIA-01/02 (21 Nov 2026): an event journal on disk with level and code, old logs pruned, and a
/// diagnostics package for support that carries no photos and no user name.</summary>
public sealed class EventLogTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 21, 10, 15, 30, 123, TimeSpan.FromHours(2));

    [Theory]
    [InlineData(CameraLogLevel.Info, "Capture timings: exposure 1.0 s.", "INFO ", "I-CAMERA")]
    [InlineData(CameraLogLevel.Error, "SCSI pass-through failed (Win32 error 31).", "ERROR", "E-LINK")]
    [InlineData(CameraLogLevel.Warning, "Camera rejected the command: S1=0x82.", "WARN ", "W-REFUSED")]
    [InlineData(CameraLogLevel.Error, "Something odd.", "ERROR", "E-CAMERA")]
    public void A_line_carries_time_level_and_code(CameraLogLevel level, string message, string levelText, string code)
    {
        var line = EventLogFormat.Line(new CameraLogEntry(At, level, message));

        Assert.Equal($"2026-11-21 10:15:30.123 +02:00 {levelText} {code} {message}", line);
    }

    [Fact]
    public void A_stage_line_is_coded_by_its_stage_and_a_multi_line_message_stays_on_one_line()
    {
        var line = EventLogFormat.Line(new CameraLogEntry(At, CameraLogLevel.Info, "Capture:\r\ndownloading.") { Stage = CaptureStage.Downloading });

        Assert.EndsWith("INFO  CAP-DOWNLOADING Capture: downloading.", line);
    }

    [Fact]
    public void Redaction_keeps_its_own_placeholder_and_replaces_the_name_only_as_a_word()
    {
        // Final review 21 Nov 2026: with the user name "User" the profile placeholder became "%<user>PROFILE%" and "Users" broke.
        var text = DiagnosticsPackage.Redact(@"C:\Users\User\Pictures\a.jpg; D:\Data\User\b.jpg; User cancelled; Users folder",
            @"C:\Users\User", "User");

        Assert.Equal(@"%USERPROFILE%\Pictures\a.jpg; D:\Data\<user>\b.jpg; <user> cancelled; Users folder", text);
    }

    [Fact]
    public void Entries_go_to_one_file_per_day()
    {
        using var dir = new TempDirectory();
        var log = new EventLogFile(dir.Path);

        log.Append(new CameraLogEntry(At, CameraLogLevel.Info, "first"));
        log.Append(new CameraLogEntry(At.AddMinutes(1), CameraLogLevel.Error, "second"));

        var lines = File.ReadAllLines(dir.Combine("events_20261121.log"));
        Assert.Equal(2, lines.Length);
        Assert.EndsWith("first", lines[0]);
    }

    [Fact]
    public void Pruning_drops_old_logs_of_this_app_only_and_keeps_today()
    {
        using var dir = new TempDirectory();
        var now = new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Local);
        var old = now.AddDays(-40).ToUniversalTime();
        dir.WriteFile("pslr_20261010_100000.log", old);
        dir.WriteFile("crash_20261010.log", old);
        dir.WriteFile("events_20261010.log", old);
        dir.WriteFile("notes.txt", old);
        dir.WriteFile("pslr_20261121_090000.log", now.ToUniversalTime());

        var deleted = LogRetention.Prune(dir.Path, now, TimeSpan.FromDays(30), long.MaxValue);

        Assert.Equal(3, deleted);
        Assert.True(File.Exists(dir.Combine("notes.txt")));
        Assert.True(File.Exists(dir.Combine("pslr_20261121_090000.log")));
    }

    [Fact]
    public void Pruning_by_size_removes_the_oldest_first_but_never_today()
    {
        using var dir = new TempDirectory();
        var now = new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Local);
        dir.WriteFile("pslr_a.log", now.AddDays(-3).ToUniversalTime(), bytes: 100);
        dir.WriteFile("pslr_b.log", now.AddDays(-2).ToUniversalTime(), bytes: 100);
        dir.WriteFile("pslr_c.log", now.ToUniversalTime(), bytes: 300);

        LogRetention.Prune(dir.Path, now, TimeSpan.FromDays(30), maxTotalBytes: 350);

        Assert.False(File.Exists(dir.Combine("pslr_a.log")));
        Assert.False(File.Exists(dir.Combine("pslr_b.log")));
        Assert.True(File.Exists(dir.Combine("pslr_c.log")));
    }

    [Fact]
    public void The_package_holds_recent_logs_and_the_facts_with_the_user_name_removed()
    {
        using var dir = new TempDirectory();
        using var outDir = new TempDirectory();
        var now = new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Local);
        var profile = @"C:\Users\Photographer";
        File.WriteAllText(dir.Combine("events_20261121.log"), $"saved {profile}\\Pictures\\a.jpg for Photographer");
        File.SetLastWriteTime(dir.Combine("events_20261121.log"), now);
        dir.WriteFile("pslr_20260101_000000.log", now.AddDays(-60).ToUniversalTime());
        dir.WriteFile("shot.jpg", now.ToUniversalTime());
        var zip = outDir.Combine("diag.zip");

        var files = DiagnosticsPackage.Write(zip, dir.Path, [("App", "0.9.0"), ("Output folder", profile + @"\Pictures")],
            now, TimeSpan.FromDays(14), profile, "Photographer");

        using var archive = ZipFile.OpenRead(zip);
        Assert.Equal(["about.txt", "events_20261121.log"], archive.Entries.Select(e => e.FullName).Order().ToArray());
        Assert.Equal(1, files);
        var log = new StreamReader(archive.GetEntry("events_20261121.log")!.Open()).ReadToEnd();
        var about = new StreamReader(archive.GetEntry("about.txt")!.Open()).ReadToEnd();
        Assert.DoesNotContain("Photographer", log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Photographer", about, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"%USERPROFILE%\Pictures\a.jpg", log, StringComparison.Ordinal);
        Assert.Contains("App: 0.9.0", about, StringComparison.Ordinal);
    }
}
