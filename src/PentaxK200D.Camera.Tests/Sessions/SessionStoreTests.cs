using System.Diagnostics;
using System.Text.Json.Nodes;
using PentaxK200D.Camera.Sessions;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>photo-sessions design §4.1/§4.2/§5.1 / stage 1: SessionStore.</summary>
public sealed class SessionStoreTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 17, 21, 4, 0, TimeSpan.FromHours(2));

    private readonly TempDirectory _temp = new();
    private readonly FixedTimeProvider _clock = new(T0);
    private readonly SessionStore _store;

    public SessionStoreTests()
    {
        _store = new SessionStore(_clock);
    }

    public void Dispose() => _temp.Dispose();

    private string SessionJsonPath(string folder) => Path.Combine(folder, SessionFolderLayout.SessionFileName);

    [Fact]
    public void Create_WritesSessionJsonAndHiddenCacheFolder()
    {
        var folder = _temp.Combine("2026-11-17 Слайды");
        var options = new SessionOptions { NamePrefix = "Slide", FileFormat = CaptureFileFormat.Pef, SaveJpegCompanion = true };

        var result = _store.Create(folder, "Слайды Kodachrome", options, new SessionCameraInfo { Model = "PENTAX K200D", Firmware = "1.01.00.05" });

        Assert.True(result.Success, result.ToString());
        var session = result.Value!;
        Assert.NotEqual(Guid.Empty, session.Id);
        Assert.Equal(folder, session.FolderPath);
        Assert.Equal(T0, session.CreatedAt);

        var json = File.ReadAllText(SessionJsonPath(folder));
        var node = JsonNode.Parse(json)!.AsObject();
        Assert.Equal(1, (int)node["schema"]!);
        Assert.Equal(session.Id, Guid.Parse((string)node["id"]!));
        Assert.Equal("Слайды Kodachrome", (string)node["name"]!);
        Assert.Contains("\"createdAt\": \"2026-11-17T21:04:00+02:00\"", json);
        Assert.Contains("Слайды Kodachrome", json); // not \u-escaped
        Assert.Equal("Pef", (string)node["options"]!["fileFormat"]!);
        Assert.Equal("Slide", (string)node["options"]!["namePrefix"]!);
        Assert.True(node.ContainsKey("interval"));
        Assert.Null(node["interval"]);
        Assert.DoesNotContain("serial", json, StringComparison.OrdinalIgnoreCase);

        var bytes = File.ReadAllBytes(SessionJsonPath(folder));
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..], "session.json must be UTF-8 without BOM");

        var cache = new DirectoryInfo(Path.Combine(folder, SessionFolderLayout.CacheFolderName));
        Assert.True(cache.Exists);
        Assert.True(cache.Attributes.HasFlag(FileAttributes.Hidden));
        Assert.False(File.GetAttributes(SessionJsonPath(folder)).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void Create_InNonEmptyFolder_LeavesExistingFilesUntouched()
    {
        var existing = _temp.WriteFile("IMGP0001.PEF", new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), bytes: 123);
        var before = File.ReadAllBytes(existing);

        var result = _store.Create(_temp.Path, "Old output", new SessionOptions());

        Assert.True(result.Success, result.ToString());
        Assert.Equal(before, File.ReadAllBytes(existing));
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), File.GetLastWriteTimeUtc(existing));
        Assert.True(File.Exists(SessionJsonPath(_temp.Path)));
    }

    [Fact]
    public void Create_Twice_IsRefusedWithoutException()
    {
        var first = _store.Create(_temp.Path, "One", new SessionOptions());
        var original = File.ReadAllText(SessionJsonPath(_temp.Path));

        var second = _store.Create(_temp.Path, "Two", new SessionOptions());

        Assert.True(first.Success);
        Assert.False(second.Success);
        Assert.Equal(SessionResultCode.AlreadyASession, second.Code);
        Assert.NotNull(second.Message);
        Assert.Equal(original, File.ReadAllText(SessionJsonPath(_temp.Path)));
    }

    [Fact]
    public void Create_WithRelativePath_IsInvalidArgument()
    {
        var result = _store.Create("relative\\folder", "x", new SessionOptions());
        Assert.Equal(SessionResultCode.InvalidArgument, result.Code);
    }

    [Fact]
    public void Open_PreservesUnknownFieldsOnSave_AndUpdatesLastOpenedAt()
    {
        var id = Guid.NewGuid();
        File.WriteAllText(SessionJsonPath(_temp.Path), $$"""
            {
              "schema": 1,
              "id": "{{id}}",
              "name": "Future",
              "createdAt": "2026-11-01T10:00:00+02:00",
              "lastOpenedAt": "2026-11-02T10:00:00+02:00",
              "camera": { "model": "PENTAX K200D", "firmware": "1.01.00.05", "lensHint": "DA 35" },
              "options": { "namePrefix": "F", "fileFormat": "Dng", "futureOption": 42 },
              "interval": { "intervalSeconds": 30, "totalFrames": 120, "framesTaken": 37, "nextFrameNumber": 38,
                            "pausedAt": "2026-11-02T11:00:00+02:00", "reason": "connectionLost" },
              "notes": "n",
              "ratings": { "Slide_0001.PEF": 5 },
              "tags": ["a", "b"]
            }
            """);

        _clock.Now = T0.AddHours(1);
        var opened = _store.Open(_temp.Path);

        Assert.True(opened.Success, opened.ToString());
        Assert.False(opened.WasRecovered);
        var session = opened.Value!;
        Assert.Equal(id, session.Id);
        Assert.Equal(T0.AddHours(1), session.LastOpenedAt);
        Assert.Equal(CaptureFileFormat.Dng, session.Options.FileFormat);
        Assert.Equal(37, session.Interval!.FramesTaken);
        Assert.Equal(120, session.Interval.TotalFrames);

        var saved = JsonNode.Parse(File.ReadAllText(SessionJsonPath(_temp.Path)))!.AsObject();
        Assert.Equal(5, (int)saved["ratings"]!["Slide_0001.PEF"]!);
        Assert.Equal(2, saved["tags"]!.AsArray().Count);
        Assert.Equal(42, (int)saved["options"]!["futureOption"]!);
        Assert.Equal("DA 35", (string)saved["camera"]!["lensHint"]!);
        Assert.Equal("connectionLost", (string)saved["interval"]!["reason"]!);
        Assert.Equal("2026-11-17T22:04:00+02:00", (string)saved["lastOpenedAt"]!);
        Assert.True(File.Exists(SessionJsonPath(_temp.Path) + ".bak"));
    }

    [Fact]
    public void AnalysisRegionRoundTrips()
    {
        // Plan 3 (subject region): the drawn region is an app option of the shoot, kept in session.json.
        var region = PentaxK200D.Core.Models.Analysis.RegionOfInterest.TryCreate(
            0.25, 0.3, 0.2, 0.15, PentaxK200D.Core.Models.Analysis.RegionSource.User)!;
        _store.Create(_temp.Path, "Region", new SessionOptions { AnalysisRegion = region });

        var opened = _store.Open(_temp.Path).Value!;

        Assert.Equal(region, opened.Options.AnalysisRegion);
        var saved = JsonNode.Parse(File.ReadAllText(SessionJsonPath(_temp.Path)))!.AsObject();
        Assert.Equal(0.25, (double)saved["options"]!["analysisRegion"]!["x"]!, 9);
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"analysisRegion\": { \"x\": 0.5, \"y\": 0.5, \"width\": 0.001, \"height\": 0.2 }")]
    [InlineData(", \"analysisRegion\": \"nonsense\"")]
    public void MissingOrInvalidRegionReadsNull(string regionJson)
    {
        File.WriteAllText(SessionJsonPath(_temp.Path), $$"""
            {
              "schema": 1, "id": "{{Guid.NewGuid()}}", "name": "Old",
              "createdAt": "2026-11-01T10:00:00+02:00", "lastOpenedAt": "2026-11-02T10:00:00+02:00",
              "options": { "namePrefix": "F"{{regionJson}} }
            }
            """);

        var opened = _store.Open(_temp.Path);

        Assert.True(opened.Success, opened.ToString());
        Assert.Null(opened.Value!.Options.AnalysisRegion);
    }

    [Fact]
    public void Read_ChangesNothingOnDisk()
    {
        _store.Create(_temp.Path, "x", new SessionOptions());
        var before = File.ReadAllText(SessionJsonPath(_temp.Path));
        _clock.Now = T0.AddDays(1);

        var read = _store.Read(_temp.Path);

        Assert.True(read.Success);
        Assert.Equal(before, File.ReadAllText(SessionJsonPath(_temp.Path)));
    }

    [Fact]
    public void Open_WithoutSessionJson_IsNotASession()
    {
        var result = _store.Open(_temp.Path);
        Assert.Equal(SessionResultCode.NotASession, result.Code);
        Assert.False(File.Exists(SessionJsonPath(_temp.Path)));
    }

    [Fact]
    public void Open_MissingFolder_IsFolderNotFound()
    {
        var result = _store.Open(_temp.Combine("nope"));
        Assert.Equal(SessionResultCode.FolderNotFound, result.Code);
    }

    [Fact]
    public void OpenOrRecover_CorruptSessionJson_IsBackedUpAndRebuilt()
    {
        var folder = _temp.Combine("Kodachrome");
        Directory.CreateDirectory(folder);
        File.WriteAllText(SessionJsonPath(folder), "{ \"schema\": 1, \"id\": ");
        _temp.WriteFile(@"Kodachrome\Slide_0002.PEF", new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc));
        _temp.WriteFile(@"Kodachrome\Slide_0001.PEF", new DateTime(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc));

        Assert.Equal(SessionResultCode.CorruptSessionFile, _store.Open(folder).Code);

        var result = _store.OpenOrRecover(folder);

        Assert.True(result.Success, result.ToString());
        Assert.True(result.WasRecovered);
        Assert.Equal(SessionResultCode.Recovered, result.Code);
        Assert.NotNull(result.CorruptFileBackupPath);
        Assert.Equal(Path.Combine(folder, "session.json.corrupt-20261117-210400"), result.CorruptFileBackupPath);
        Assert.Equal("{ \"schema\": 1, \"id\": ", File.ReadAllText(result.CorruptFileBackupPath!));
        Assert.NotEmpty(result.Warnings);

        var session = result.Value!;
        Assert.Equal("Kodachrome", session.Name);
        // Earliest frame time (2026-11-09 12:00 UTC) in the session's +02:00 zone.
        Assert.Equal(new DateTimeOffset(2026, 11, 9, 14, 0, 0, TimeSpan.FromHours(2)), session.CreatedAt);
        Assert.True(_store.Read(folder).Success);
        Assert.True(Directory.Exists(Path.Combine(folder, SessionFolderLayout.CacheFolderName)));
    }

    [Fact]
    public void OpenOrRecover_ANewerSessionFileWithoutAnId_IsNotReplaced()
    {
        // Review 20 Nov 2026: a session.json from a newer version that this one cannot read (no "id" it knows) used to be
        // moved aside as corrupt and replaced by a new session with a new id.
        var folder = _temp.Combine("FromTheFuture");
        Directory.CreateDirectory(folder);
        const string json = "{ \"schema\": 99, \"sessionId\": \"5b0d5f8e-1d7b-4a43-9d0b-1f1b2c3d4e5f\", \"name\": \"Future\" }";
        File.WriteAllText(SessionJsonPath(folder), json);

        var result = _store.OpenOrRecover(folder);

        Assert.False(result.Success);
        Assert.Equal(json, File.ReadAllText(SessionJsonPath(folder)));
        Assert.Empty(Directory.GetFiles(folder, "session.json.corrupt-*"));
        Assert.Contains("newer", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OpenOrRecover_PlainFolder_CreatesSessionFromFolder()
    {
        var result = _store.OpenOrRecover(_temp.Path);

        Assert.True(result.WasRecovered);
        Assert.Null(result.CorruptFileBackupPath);
        Assert.Equal(Path.GetFileName(_temp.Path), result.Value!.Name);
        Assert.True(File.Exists(SessionJsonPath(_temp.Path)));
    }

    [Fact]
    public void OpenOrRecover_ValidSession_OpensWithoutRecovery()
    {
        var created = _store.Create(_temp.Path, "x", new SessionOptions()).Value!;
        var result = _store.OpenOrRecover(_temp.Path);
        Assert.False(result.WasRecovered);
        Assert.Equal(created.Id, result.Value!.Id);
    }

    [Fact]
    public void Save_IsAtomic_LeavesNoPartFile_AndKeepsBackup()
    {
        var session = _store.Create(_temp.Path, "x", new SessionOptions()).Value!;

        var saved = _store.Save(session with
        {
            Notes = "second",
            Interval = new PausedIntervalState { IntervalSeconds = 30, TotalFrames = null, FramesTaken = 3, NextFrameNumber = 4, PausedAt = T0 }
        });

        Assert.True(saved.Success, saved.ToString());
        Assert.False(File.Exists(SessionJsonPath(_temp.Path) + ".part"));
        Assert.True(File.Exists(SessionJsonPath(_temp.Path) + ".bak"));
        Assert.Contains("\"notes\": \"\"", File.ReadAllText(SessionJsonPath(_temp.Path) + ".bak"));
        var reread = _store.Read(_temp.Path).Value!;
        Assert.Equal("second", reread.Notes);
        Assert.True(reread.Interval!.RunUntilStopped);
        Assert.Empty(Directory.GetFiles(_temp.Path, "*.part"));
    }

    [Fact]
    public void A_paused_bracketed_sequence_keeps_its_plan_across_a_restart()
    {
        // 21 Nov 2026: the stop time, brackets and the attention pause of a paused sequence (D11) were never written to
        // session.json - after a restart it continued as a plain interval.
        var session = _store.Create(_temp.Path, "x", new SessionOptions()).Value!;
        var paused = new PausedIntervalState
        {
            IntervalSeconds = 60, TotalFrames = 100, FramesTaken = 37, PausedAt = T0, StopAt = T0.AddHours(6),
            BracketOffsets = "-1, 0, +1", BulbLadder = "30, 60", IsoBracket = "100, 800", PauseOnAttention = true
        };

        Assert.True(_store.Save(session with { Interval = paused }).Success);
        var reread = _store.Read(_temp.Path).Value!.Interval!;

        Assert.Equal(T0.AddHours(6), reread.StopAt);
        Assert.Equal("-1, 0, +1", reread.BracketOffsets);
        Assert.Equal("30, 60", reread.BulbLadder);
        Assert.Equal("100, 800", reread.IsoBracket);
        Assert.True(reread.PauseOnAttention);
        Assert.False(reread.WasRunning);
    }

    [Fact]
    public void A_sequence_that_was_running_when_the_app_closed_is_marked_so()
    {
        // FR v1.0 FR-INT-06 (21 Nov 2026): the running snapshot survives a crash and says it was not a pause.
        var session = _store.Create(_temp.Path, "x", new SessionOptions()).Value!;
        var running = new PausedIntervalState { IntervalSeconds = 10, TotalFrames = 50, FramesTaken = 12, PausedAt = T0, WasRunning = true };

        Assert.True(_store.Save(session with { Interval = running }).Success);

        Assert.True(_store.Read(_temp.Path).Value!.Interval!.WasRunning);
    }

    [Fact]
    public void The_shutter_delay_and_iso_bracket_of_a_session_are_kept()
    {
        // FR v1.0 FR-CAP-04 / FR-AUT-03 (21 Nov 2026): session options, like the name prefix.
        var session = _store.Create(_temp.Path, "x", new SessionOptions { ShutterDelaySeconds = 10, IsoBracket = "100, 400" }).Value!;

        Assert.True(_store.Save(session).Success);
        var options = _store.Read(_temp.Path).Value!.Options;

        Assert.Equal(10, options.ShutterDelaySeconds);
        Assert.Equal("100, 400", options.IsoBracket);
    }

    [Fact]
    public void The_advice_genre_of_a_session_is_kept_and_an_unknown_one_means_the_settings_default()
    {
        // ONNX plan v7 T6.9: null = the Settings default; Any = Auto.
        var session = _store.Create(_temp.Path, "x", new SessionOptions { AdviceGenre = PentaxK200D.Core.Models.Analysis.AdviceGenre.Product }).Value!;
        Assert.True(_store.Save(session).Success);
        Assert.Equal(PentaxK200D.Core.Models.Analysis.AdviceGenre.Product, _store.Read(_temp.Path).Value!.Options.AdviceGenre);

        Assert.True(_store.Save(session with { Options = session.Options with { AdviceGenre = null } }).Success);
        Assert.Null(_store.Read(_temp.Path).Value!.Options.AdviceGenre);

        File.WriteAllText(SessionJsonPath(_temp.Path), $$"""
            {
              "schema": 1, "id": "{{Guid.NewGuid()}}", "name": "Newer",
              "createdAt": "2026-11-01T10:00:00+02:00", "lastOpenedAt": "2026-11-02T10:00:00+02:00",
              "options": { "adviceGenre": "Wildlife" }
            }
            """);
        var read = _store.Read(_temp.Path);
        Assert.True(read.Success, read.ToString());
        Assert.Null(read.Value!.Options.AdviceGenre);
        Assert.Contains(read.Warnings, w => w.Contains("advice genre", StringComparison.Ordinal));
    }

    // Rules R6 (docs/rules-integration-plan.md §8.4, AT-R31 gate): the shoot's intent is kept; an old session.json without it and an
    // unknown one from a newer version both read as "no intent" (the latter with a warning).
    [Fact]
    public void The_intent_of_a_session_is_kept_and_an_old_or_unknown_one_means_none()
    {
        var session = _store.Create(_temp.Path, "x", new SessionOptions { Intent = PentaxK200D.Core.Models.Analysis.ShootIntent.LowKey }).Value!;
        Assert.True(_store.Save(session).Success);
        Assert.Equal(PentaxK200D.Core.Models.Analysis.ShootIntent.LowKey, _store.Read(_temp.Path).Value!.Options.Intent);

        // R6 review I3/M4: a list (a newer version's "set of tags") is read, never taken for a corrupt file; a comma list in a string is
        // not parsed as enum flags.
        foreach (var (options, expected) in new (string, PentaxK200D.Core.Models.Analysis.ShootIntent?)[]
                 {
                     ("{ \"intent\": [\"Fireworks\", \"Silhouette\", \"LowKey\"] }", PentaxK200D.Core.Models.Analysis.ShootIntent.Silhouette),
                     ("{ \"intent\": \"LowKey,Silhouette\" }", null),
                     ("{ \"intent\": 3 }", null)
                 })
        {
            File.WriteAllText(SessionJsonPath(_temp.Path), $$"""
                {
                  "schema": 1, "id": "{{Guid.NewGuid()}}", "name": "Newer",
                  "createdAt": "2026-11-01T10:00:00+02:00", "lastOpenedAt": "2026-11-02T10:00:00+02:00",
                  "options": {{options}}
                }
                """);
            var read = _store.Read(_temp.Path);
            Assert.True(read.Success, read.ToString());
            Assert.Equal("Newer", read.Value!.Name);
            Assert.Equal(expected, read.Value.Options.Intent);
        }

        foreach (var (options, warns) in new[] { ("{ \"adviceGenre\": \"Landscape\" }", false), ("{ \"intent\": \"Fireworks\" }", true) })
        {
            File.WriteAllText(SessionJsonPath(_temp.Path), $$"""
                {
                  "schema": 1, "id": "{{Guid.NewGuid()}}", "name": "Older",
                  "createdAt": "2026-11-01T10:00:00+02:00", "lastOpenedAt": "2026-11-02T10:00:00+02:00",
                  "options": {{options}}
                }
                """);
            var read = _store.Read(_temp.Path);
            Assert.True(read.Success, read.ToString());
            Assert.Null(read.Value!.Options.Intent);
            Assert.Equal(warns, read.Warnings.Any(w => w.Contains("intent", StringComparison.Ordinal)));
        }
    }

    // Rules mode RM-A2: the style chosen for the session is kept as options.stylePackId - also when the pack is not installed; an older
    // session.json has none.
    [Fact]
    public void The_style_of_a_session_is_kept_as_stylePackId()
    {
        var session = _store.Create(_temp.Path, "x", new SessionOptions { StylePackId = "ext.style.forest" }).Value!;
        Assert.True(_store.Save(session).Success);

        Assert.Equal("ext.style.forest", _store.Read(_temp.Path).Value!.Options.StylePackId);
        Assert.Contains("\"stylePackId\": \"ext.style.forest\"", File.ReadAllText(SessionJsonPath(_temp.Path)), StringComparison.Ordinal);

        Assert.True(_store.Save(session with { Options = session.Options with { StylePackId = null } }).Success);
        Assert.Null(_store.Read(_temp.Path).Value!.Options.StylePackId);
    }

    [Fact]
    public void Save_ToMissingFolder_FailsWithoutCreatingIt()
    {
        var session = _store.Create(_temp.Path, "x", new SessionOptions()).Value!;
        var gone = session with { FolderPath = _temp.Combine("gone") };

        var result = _store.Save(gone);

        Assert.Equal(SessionResultCode.FolderNotFound, result.Code);
        Assert.False(Directory.Exists(gone.FolderPath));
    }

    [Fact]
    public void EnumerateFrames_PairsRawWithCompanion_ExcludesNonFrames_NewestFirst()
    {
        var t = new DateTime(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);
        _temp.WriteFile("Slide_0001.PEF", t, 100);
        _temp.WriteFile("Slide_0001.JPG", t, 10);
        _temp.WriteFile("slide_0002.pef", t.AddMinutes(1), 100);
        _temp.WriteFile("SLIDE_0002.jpeg", t.AddMinutes(1), 20);
        _temp.WriteFile("Scan_0003.DNG", t.AddMinutes(2), 200);
        _temp.WriteFile("Lonely.Jpg", t.AddMinutes(3), 5);
        _temp.WriteFile("Slide_0004.PEF.part", t.AddMinutes(9));
        _temp.WriteFile("session.json.bak", t.AddMinutes(9));
        _temp.WriteFile("notes.txt", t.AddMinutes(9));
        _temp.WriteFile(@"_test\T_0001.JPG", t.AddMinutes(9));
        _temp.WriteFile(@".k200d\thumb.jpg", t.AddMinutes(9));
        _temp.WriteFile(@"sub\Other.PEF", t.AddMinutes(9));
        _store.Create(_temp.Path, "x", new SessionOptions());

        var result = _store.EnumerateFrames(_temp.Path);

        Assert.True(result.Success, result.ToString());
        var frames = result.Value!;
        Assert.Equal(["Lonely.Jpg", "Scan_0003.DNG", "slide_0002.pef", "Slide_0001.PEF"], frames.Select(f => f.FileName));
        Assert.Null(frames[0].CompanionFilePath);
        Assert.Equal(frames[0].FilePath, frames[0].PreviewSourcePath);
        Assert.Equal(_temp.Combine("SLIDE_0002.jpeg"), frames[2].CompanionFilePath);
        Assert.Equal(120, frames[2].TotalBytes);
        Assert.Equal(_temp.Combine("Slide_0001.JPG"), frames[3].PreviewSourcePath);
        Assert.Equal(_temp.Combine("Slide_0001.PEF"), frames[3].FilePath);
        Assert.All(frames, f => Assert.False(f.IsTestShot));

        var tests = _store.EnumerateTestShots(_temp.Path);
        Assert.True(tests.Success);
        var test = Assert.Single(tests.Value!);
        Assert.True(test.IsTestShot);
        Assert.Equal("T_0001.JPG", test.FileName);
    }

    [Fact]
    public void EnumerateTestShots_WithoutTestFolder_IsEmpty()
    {
        var result = _store.EnumerateTestShots(_temp.Path);
        Assert.True(result.Success);
        Assert.Empty(result.Value!);
    }

    [Fact]
    public void EnumerateFrames_MissingFolder_IsFolderNotFound()
    {
        Assert.Equal(SessionResultCode.FolderNotFound, _store.EnumerateFrames(_temp.Combine("nope")).Code);
    }

    [Fact]
    public void EnumerateFrames_ThousandRawJpegPairs_IsFast()
    {
        var t = new DateTime(2026, 11, 17, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 1; i <= 1000; i++)
        {
            _temp.WriteFile($"Slide_{i:0000}.PEF", t.AddSeconds(i), 1);
            _temp.WriteFile($"Slide_{i:0000}.JPG", t.AddSeconds(i), 1);
        }

        var stopwatch = Stopwatch.StartNew();
        var result = _store.EnumerateFrames(_temp.Path);
        stopwatch.Stop();

        Assert.True(result.Success);
        Assert.Equal(1000, result.Value!.Count);
        Assert.All(result.Value, f => Assert.NotNull(f.CompanionFilePath));
        Assert.Equal("Slide_1000.PEF", result.Value[0].FileName);
        Assert.Equal("Slide_0001.PEF", result.Value[^1].FileName);
        Assert.True(stopwatch.ElapsedMilliseconds < 1000, $"took {stopwatch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void GetSummary_CountsFramesAndTestShots()
    {
        var t = new DateTime(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);
        _temp.WriteFile("A_0001.PEF", t, 100);
        _temp.WriteFile("A_0001.JPG", t, 10);
        _temp.WriteFile("A_0002.PEF", t.AddMinutes(1), 100);
        _temp.WriteFile(@"_test\T1.JPG", t.AddMinutes(2), 7);
        _temp.WriteFile(@"_test\T2.JPG", t.AddMinutes(3), 7);

        var summary = _store.GetSummary(_temp.Path);

        Assert.True(summary.IsFolderAvailable);
        Assert.Equal(2, summary.FrameCount);
        Assert.Equal(2, summary.TestShotCount);
        Assert.Equal(_temp.Combine("A_0002.PEF"), summary.NewestFramePath);
        Assert.Equal(224, summary.TotalBytes);
    }

    [Fact]
    public void GetSummary_MissingFolder_IsUnavailableNotAnException()
    {
        var summary = _store.GetSummary(_temp.Combine("unplugged"));
        Assert.False(summary.IsFolderAvailable);
        Assert.Equal(0, summary.FrameCount);
        Assert.Null(summary.NewestFrame);
        Assert.NotNull(summary.Message);
    }
}
