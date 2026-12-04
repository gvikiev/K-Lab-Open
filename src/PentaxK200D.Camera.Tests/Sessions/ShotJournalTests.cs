using System.Text.Json;
using PentaxK200D.Camera.Sessions;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>FR v1.0 FR-SES-02 (21 Nov 2026): one line per shot in the session's .k200d\shots.jsonl - when, what was asked
/// for, how long it took and how it ended, including the shots that failed.</summary>
public sealed class ShotJournalTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 21, 22, 15, 0, TimeSpan.FromHours(2));

    [Fact]
    public void Each_shot_is_one_json_line_with_a_relative_file_path()
    {
        using var dir = new TempDirectory();
        var saved = new ShotRecord
        {
            At = At, Kind = "kept", Saved = true, FilePath = dir.Combine("IMGP0001.PEF"), CompanionFilePath = dir.Combine("IMGP0001.JPG"),
            Format = CaptureFileFormat.Pef, ShutterSpeed = "1/125", Iso = "400", Timings = new CaptureTimings(TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(0.2)),
            SequenceFrame = 3
        };
        var failed = new ShotRecord { At = At.AddSeconds(30), Kind = "kept", Saved = false, Error = "SCSI pass-through failed (Win32 error 31)." };

        Assert.True(ShotJournal.Append(dir.Path, saved));
        Assert.True(ShotJournal.Append(dir.Path, failed));

        var lines = File.ReadAllLines(dir.Combine(".k200d", ShotJournal.FileName));
        Assert.Equal(2, lines.Length);
        using var first = JsonDocument.Parse(lines[0]);
        Assert.Equal("IMGP0001.PEF", first.RootElement.GetProperty("file").GetString());
        Assert.Equal("IMGP0001.JPG", first.RootElement.GetProperty("companion").GetString());
        Assert.Equal(4.0, first.RootElement.GetProperty("downloadSeconds").GetDouble(), 3);
        Assert.Equal(3, first.RootElement.GetProperty("sequenceFrame").GetInt32());
        using var second = JsonDocument.Parse(lines[1]);
        Assert.False(second.RootElement.GetProperty("saved").GetBoolean());
        Assert.Contains("Win32 error 31", second.RootElement.GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.False(second.RootElement.TryGetProperty("file", out _));
    }

    [Fact]
    public void A_folder_that_cannot_be_written_is_reported_not_thrown() =>
        Assert.False(ShotJournal.Append(@"Z:\does\not\exist\" + Guid.NewGuid().ToString("N"), new ShotRecord { At = At, Kind = "kept", Saved = true }));
}
