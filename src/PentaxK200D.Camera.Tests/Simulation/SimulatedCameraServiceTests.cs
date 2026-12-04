// These tests check that an exposure mode in CameraSettingsUpdate (obsolete) is never sent or is reported as skipped.
#pragma warning disable CS0618
using System.Diagnostics;
using System.Security.Cryptography;
using PentaxK200D.Camera.Services;
using PentaxK200D.Camera.Simulation;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Tests.Simulation;

/// <summary>
/// The camera simulator (<see cref="SimulatedCameraService"/>, camera-simulator doc) is a test tool, so it is tested like one:
/// it must honour the <c>ICameraService</c> contract the app relies on (failures returned not thrown, wording the failure
/// classifier recognises, files written atomically, "never delete unsaved" frames left in the buffer) and every scripted fault
/// must behave the same way every time.
/// </summary>
public sealed class SimulatedCameraServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "k200d-sim-tests-" + Guid.NewGuid().ToString("N"));

    public SimulatedCameraServiceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // Temp folder: best effort.
        }
    }

    private static SimulationOptions Instant(FaultScript? faults = null, int pending = 0, int seed = 1) =>
        new() { SpeedFactor = 0, Faults = faults ?? FaultScript.None, InitialPendingFrames = pending, Seed = seed, Rendering = RenderingMode.Static };

    private CaptureRequest Shot(string prefix = "shot", Action<CaptureRequestBuilder>? configure = null)
    {
        var b = new CaptureRequestBuilder { OutputDirectory = _dir, Prefix = prefix };
        configure?.Invoke(b);
        return b.Build();
    }

    private sealed class CaptureRequestBuilder
    {
        public required string OutputDirectory { get; init; }
        public required string Prefix { get; init; }
        public string? Iso { get; set; }
        public string? Shutter { get; set; }
        public string? Aperture { get; set; }
        public CaptureFileFormat? Format { get; set; }
        public bool Companion { get; set; }
        public bool AutoFocus { get; set; }
        public TimeSpan? Bulb { get; set; }

        public CaptureRequest Build() => new()
        {
            OutputDirectory = OutputDirectory, OutputFilePrefix = Prefix, Iso = Iso, ShutterSpeed = Shutter, Aperture = Aperture,
            FileFormat = Format, SaveJpegCompanion = Companion, AutoFocusBeforeShot = AutoFocus, BulbDuration = Bulb
        };
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    // ---- capture stages (FR v1.0 FR-CAP-03, 21 Nov 2026) ----------------------------------------------------------------

    [Fact]
    public async Task A_capture_reports_its_stages_in_order_and_how_long_each_took()
    {
        using var camera = new SimulatedCameraService(Instant());
        var stages = new List<CaptureStage>();
        camera.LogEmitted += (_, entry) => { if (entry.Stage is { } stage) { stages.Add(stage); } };

        var result = await camera.CaptureAsync(Shot("staged"));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal([CaptureStage.Exposing, CaptureStage.Downloading, CaptureStage.Saving], stages);
        Assert.NotNull(result.Timings);
    }

    [Fact]
    public async Task A_raw_plus_jpeg_capture_shows_downloading_again_for_the_jpeg_companion()
    {
        // Review 22 Nov 2026: the companion's download ran under "Saving the frame…" - the longest part of a PEF + JPEG shot
        // was labelled as the disk write.
        var samples = Path.Combine(_dir, "samples");
        Directory.CreateDirectory(samples);
        File.WriteAllBytes(Path.Combine(samples, "a.pef"), [0x49, 0x49, 0x2A, 0x00, 1, 2, 3, 4, 5, 6, 7, 8]);
        using var camera = new SimulatedCameraService(Instant(), new FolderFrameSource(samples));
        var stages = new List<CaptureStage>();
        camera.LogEmitted += (_, entry) => { if (entry.Stage is { } stage) { stages.Add(stage); } };

        var result = await camera.CaptureAsync(Shot("pair", b => { b.Format = CaptureFileFormat.Pef; b.Companion = true; }));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.NotNull(result.CompanionFilePath);
        Assert.Equal([CaptureStage.Exposing, CaptureStage.Downloading, CaptureStage.Saving, CaptureStage.Downloading, CaptureStage.Saving], stages);
    }

    // ---- status ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Status_describes_a_connected_K200D_without_inventing_battery_or_buffer_data()
    {
        using var camera = new SimulatedCameraService(Instant());
        var status = await camera.GetStatusAsync();

        Assert.True(status.IsConnected);
        Assert.Equal("K200D", status.CameraModel);
        Assert.Null(status.Battery);                 // the real service does not report it either (audit D8)
        Assert.Null(status.FreeShotsRemaining);
        Assert.Contains(SimulatedCameraService.Banner, status.RawText);
        Assert.Equal("SIM-1.0", status.FirmwareVersion);
        Assert.Equal("true", status.RawFields["simulated"]);
    }

    [Fact]
    public async Task ApplySettings_changes_what_the_status_reports_and_rejects_a_bad_iso()
    {
        using var camera = new SimulatedCameraService(Instant());

        camera.Control.Dial = ModeDial.AperturePriority;
        var ok = await camera.ApplySettingsAsync(new CameraSettingsUpdate
        {
            Iso = "400", Aperture = "2.8", AutoFocusMode = AutoFocusMode.AfC, DriveMode = DriveMode.SelfTimer2
        });
        Assert.True(ok.Success);
        Assert.Equal(ExposureMode.AperturePriority, ok.Status!.ExposureModeValue);
        Assert.Equal("400", ok.Status.CurrentIso);
        Assert.Equal("2.8", ok.Status.CurrentAperture);
        Assert.Equal(AutoFocusMode.AfC, ok.Status.AutoFocusModeValue);
        Assert.Equal(DriveMode.SelfTimer2, ok.Status.DriveModeValue);

        var bad = await camera.ApplySettingsAsync(new CameraSettingsUpdate { Iso = "6400" });
        Assert.False(bad.Success);
        Assert.Contains("Invalid ISO", bad.ErrorMessage);
        Assert.Equal("400", (await camera.GetStatusAsync()).CurrentIso);   // unchanged
    }

    // ---- capture ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Capture_writes_a_valid_jpeg_and_never_overwrites_an_existing_file()
    {
        using var camera = new SimulatedCameraService(Instant());
        var first = await camera.CaptureAsync(Shot("same"));
        var second = await camera.CaptureAsync(Shot("same"));

        Assert.True(first.Success);
        Assert.True(second.Success);
        Assert.NotEqual(first.FilePath, second.FilePath);
        Assert.Equal("same.jpg", Path.GetFileName(first.FilePath));
        Assert.Equal("same_1.jpg", Path.GetFileName(second.FilePath));
        Assert.True(ImageSignature.IsValid(CaptureFileFormat.Jpeg, File.ReadAllBytes(first.FilePath!), out _));
        Assert.True(first.Status!.IsConnected);
        Assert.Empty(Directory.GetFiles(_dir, "*.part"));
    }

    [Fact]
    public async Task Capture_rejects_bad_input_before_touching_the_camera()
    {
        using var camera = new SimulatedCameraService(Instant());

        var iso = await camera.CaptureAsync(Shot(configure: b => b.Iso = "50"));
        var shutter = await camera.CaptureAsync(Shot(configure: b => b.Shutter = "fast"));
        var aperture = await camera.CaptureAsync(Shot(configure: b => b.Aperture = "-1"));
        var folder = await camera.CaptureAsync(new CaptureRequest { OutputDirectory = " " });

        Assert.All(new[] { iso, shutter, aperture, folder }, r => Assert.False(r.Success));
        Assert.Contains("Invalid ISO", iso.ErrorMessage);
        Assert.Contains("Invalid shutter speed", shutter.ErrorMessage);
        Assert.Contains("Invalid aperture", aperture.ErrorMessage);
        Assert.Contains("output directory", folder.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, camera.CaptureCalls);          // nothing reached the "camera"
        Assert.Empty(Directory.GetFiles(_dir));
    }

    // Capture-process redesign: like the real K200D (field run 21 Nov 2026), the mode is the dial's.
    [Fact]
    public async Task A_written_exposure_mode_is_ignored_and_the_dial_decides()
    {
        using var camera = new SimulatedCameraService(Instant());

        var result = await camera.ApplySettingsAsync(new CameraSettingsUpdate { ExposureMode = ExposureMode.Manual });

        Assert.True(result.Success);
        Assert.Equal(ModeDial.Program, result.Status!.ModeDial);
        Assert.Equal(ExposureMode.Program, result.Status.ExposureModeValue);

        camera.Control.Dial = ModeDial.Manual;
        Assert.Equal(ModeDial.Manual, (await camera.GetStatusAsync()).ModeDial);
    }

    [Fact]
    public async Task In_Auto_Picture_a_shutter_speed_is_taken_and_not_used_and_no_exposure_mode_is_reported()
    {
        using var camera = new SimulatedCameraService(Instant());
        camera.Control.Dial = ModeDial.AutoPicture;

        var result = await camera.ApplySettingsAsync(new CameraSettingsUpdate { ShutterSpeed = "1/1000", DriveMode = DriveMode.ContinuousHi });

        Assert.True(result.Success);
        Assert.NotEqual("1/1000", result.Status!.SetShutterSpeed);
        Assert.Equal(DriveMode.ContinuousHi, result.Status.DriveModeValue);   // drive is the app's in Auto Picture too
        Assert.Null(result.Status.ExposureModeValue);
        Assert.Equal("Auto Picture", result.Status.ExposureMode);
    }

    [Fact]
    public async Task A_plain_shot_with_the_dial_on_B_is_refused_like_the_real_service()
    {
        using var camera = new SimulatedCameraService(Instant());
        camera.Control.Dial = ModeDial.Bulb;

        var result = await camera.CaptureAsync(Shot());

        Assert.False(result.Success);
        Assert.Contains("on B", result.ErrorMessage);
    }

    [Theory]
    [InlineData("AutoPicture", ModeDial.AutoPicture)]
    [InlineData("manual", ModeDial.Manual)]
    public void The_dial_can_be_set_from_the_environment(string text, ModeDial expected) =>
        Assert.Equal(expected, SimulatorControl.FromEnvironment(name => name == SimulatorControl.EnvDial ? text : null).Dial);

    [Fact]
    public void An_unknown_dial_position_in_the_environment_is_named() =>
        Assert.Contains(SimulatorControl.EnvDial,
            Assert.Throws<FormatException>(() => SimulatorControl.FromEnvironment(name => name == SimulatorControl.EnvDial ? "Unknown" : null)).Message);

    [Fact]
    public async Task Capture_applies_the_requests_settings_and_autofocus_to_the_body()
    {
        using var camera = new SimulatedCameraService(Instant());
        camera.Control.Dial = ModeDial.Manual;                               // Tv and Av are the shot's only where the dial lets them be
        var result = await camera.CaptureAsync(Shot(configure: b => { b.Iso = "800"; b.Shutter = "1/60"; b.Aperture = "4"; b.AutoFocus = true; }));

        Assert.True(result.Success);
        Assert.Equal("800", result.Status!.CurrentIso);
        Assert.Equal("1/60", result.Status.CurrentShutterSpeed);
        Assert.Equal("4", result.Status.CurrentAperture);
        Assert.Equal(AfPoint.Center, result.Status.FocusedAfPointValue);
    }

    [Fact]
    public async Task Raw_shot_without_a_raw_sample_is_refused_honestly_and_with_a_sample_it_saves_the_file_and_a_companion()
    {
        using var builtIn = new SimulatedCameraService(Instant());
        var refused = await builtIn.CaptureAsync(Shot(configure: b => b.Format = CaptureFileFormat.Pef));
        Assert.False(refused.Success);
        Assert.Contains("no .pef sample", refused.ErrorMessage);

        var samples = Path.Combine(_dir, "samples");
        Directory.CreateDirectory(samples);
        File.WriteAllBytes(Path.Combine(samples, "a.pef"), [0x49, 0x49, 0x2A, 0x00, 1, 2, 3, 4, 5, 6, 7, 8]);
        var outDir = Path.Combine(_dir, "out");
        using var withSample = new SimulatedCameraService(Instant(), new FolderFrameSource(samples));
        var ok = await withSample.CaptureAsync(new CaptureRequest { OutputDirectory = outDir, OutputFilePrefix = "raw", FileFormat = CaptureFileFormat.Pef, SaveJpegCompanion = true });

        Assert.True(ok.Success);
        Assert.EndsWith("raw.pef", ok.FilePath);
        Assert.EndsWith("raw.jpg", ok.CompanionFilePath);
        Assert.True(File.Exists(ok.CompanionFilePath));
    }

    [Fact]
    public async Task Concurrent_captures_are_serialised_and_all_succeed_with_distinct_files()
    {
        using var camera = new SimulatedCameraService(Instant());
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => camera.CaptureAsync(Shot("par"))));

        Assert.All(results, r => Assert.True(r.Success, r.ErrorMessage));
        Assert.Equal(8, results.Select(r => r.FilePath).Distinct().Count());
        Assert.Equal(8, camera.SavedFrames);
    }

    [Fact]
    public async Task The_same_seed_gives_the_same_picture_sequence()
    {
        static async Task<string[]> Sequence(SimulatedCameraService camera, string dir)
        {
            var hashes = new List<string>();
            for (var i = 0; i < 6; i++)
            {
                var r = await camera.CaptureAsync(new CaptureRequest { OutputDirectory = dir, OutputFilePrefix = "p" + i });
                hashes.Add(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(r.FilePath!))));
            }

            return [.. hashes];
        }

        var dirA = Path.Combine(_dir, "a");
        var dirB = Path.Combine(_dir, "b");
        using var a = new SimulatedCameraService(Instant(seed: 7));
        using var b = new SimulatedCameraService(Instant(seed: 7));
        Assert.Equal(await Sequence(a, dirA), await Sequence(b, dirB));
    }

    // ---- faults ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Disconnect_fault_loses_the_link_and_the_frame()
    {
        var time = new ManualTimeProvider();
        using var camera = new SimulatedCameraService(Instant(FaultScript.Parse("disconnect@2")), timeProvider: time);

        Assert.True((await camera.CaptureAsync(Shot("one"))).Success);

        var lost = await camera.CaptureAsync(Shot("two"));
        Assert.False(lost.Success);
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(lost.ErrorMessage));
        Assert.Equal(0, camera.PendingFrames);                       // field run 1 Dec 2026: nothing to import afterwards
        Assert.Single(Directory.GetFiles(_dir, "*.jpg"));

        var down = await camera.GetStatusAsync();
        Assert.False(down.IsConnected);
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(down.RawText));
        Assert.False((await camera.CaptureAsync(Shot("three"))).Success);   // still down

        time.Advance(TimeSpan.FromSeconds(5));
        var back = await camera.GetStatusAsync();
        Assert.True(back.IsConnected);
        Assert.Equal(0, back.PendingBuffers);
    }

    [Fact]
    public async Task A_cable_pulled_by_hand_during_the_download_fails_the_shot_and_loses_the_frame()
    {
        var options = new SimulationOptions
        {
            SpeedFactor = 1, ExposureOverhead = TimeSpan.Zero, StatusDelay = TimeSpan.Zero, DownloadBase = TimeSpan.FromSeconds(30),
            Rendering = RenderingMode.Static
        };
        using var camera = new SimulatedCameraService(options);
        var downloading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        camera.LogEmitted += (_, entry) =>
        {
            if (entry.Stage == CaptureStage.Downloading)
            {
                downloading.TrySetResult();
            }
        };

        var shot = camera.CaptureAsync(Shot());
        await downloading.Task.WaitAsync(TimeSpan.FromSeconds(20));
        options.Control.LinkDown = true;
        var result = await shot.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.False(result.Success);
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(result.ErrorMessage));
        Assert.Equal(0, camera.PendingFrames);
        Assert.False(Directory.Exists(_dir) && Directory.GetFiles(_dir).Length > 0);
    }

    [Fact]
    public async Task A_cable_pulled_during_an_import_fails_it_and_saves_nothing_partial()
    {
        var options = new SimulationOptions
        {
            SpeedFactor = 1, StatusDelay = TimeSpan.Zero, DownloadBase = TimeSpan.FromSeconds(30), InitialPendingFrames = 2,
            Rendering = RenderingMode.Static
        };
        using var camera = new SimulatedCameraService(options);

        var import = camera.ImportPendingFramesAsync(new ImportRequest { OutputDirectory = _dir });
        await Task.Delay(200);
        options.Control.LinkDown = true;
        var result = await import.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.False(result.Success);
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(result.ErrorMessage));
        Assert.Empty(result.Frames);
        Assert.Equal(2, result.LeftInCamera);
        Assert.False(Directory.Exists(_dir) && Directory.GetFiles(_dir).Length > 0);
    }

    [Fact]
    public async Task Corrupt_fault_fails_the_file_check_saves_nothing_and_keeps_the_frame_in_the_camera()
    {
        using var camera = new SimulatedCameraService(Instant(FaultScript.Parse("corrupt@1")));
        var result = await camera.CaptureAsync(Shot());

        Assert.False(result.Success);
        Assert.Contains("failed the file check", result.ErrorMessage);
        Assert.Equal(CameraFailureKind.Other, CameraFailureClassifier.Classify(result.ErrorMessage));
        Assert.Equal(1, camera.PendingFrames);
        Assert.Empty(Directory.GetFiles(_dir));
        Assert.True((await camera.CaptureAsync(Shot())).Success);            // the next shot works
    }

    [Fact]
    public async Task DiskFull_fault_fails_without_a_partial_file()
    {
        using var camera = new SimulatedCameraService(Instant(FaultScript.Parse("diskfull@1")));
        var result = await camera.CaptureAsync(Shot());

        Assert.False(result.Success);
        Assert.Contains("not enough space", result.ErrorMessage);
        Assert.Equal(1, camera.PendingFrames);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Busy_and_denied_faults_use_the_wording_the_classifier_distinguishes()
    {
        using var camera = new SimulatedCameraService(Instant(FaultScript.Parse("busy@1,denied@2")));
        var busy = await camera.CaptureAsync(Shot());
        var denied = await camera.CaptureAsync(Shot());

        Assert.Equal(CameraFailureKind.Refused, CameraFailureClassifier.Classify(busy.ErrorMessage));
        Assert.Equal(CameraFailureKind.Other, CameraFailureClassifier.Classify(denied.ErrorMessage));
        Assert.Contains("Access denied", denied.ErrorMessage);
        Assert.True((await camera.GetStatusAsync()).IsConnected);            // neither takes the link down
        Assert.Equal(0, camera.PendingFrames);
    }

    [Fact]
    public async Task Timeout_fault_gives_up_after_the_hang_timeout_and_leaves_the_frame_pending()
    {
        using var camera = new SimulatedCameraService(Instant(FaultScript.Parse("timeout@1")));
        var result = await camera.CaptureAsync(Shot());

        Assert.False(result.Success);
        Assert.Contains("Timed out", result.ErrorMessage);
        Assert.Equal(1, camera.PendingFrames);
    }

    [Fact]
    public async Task A_hanging_capture_is_cancellable_and_returns_instead_of_throwing()
    {
        // Static frames: the realistic renderer draws a 1536 px frame before the hang, uncancellable CPU work that took 13 s
        // on a loaded machine (20 Nov 2026) and failed the time bound. Only the cancellable hang is under test here.
        var options = new SimulationOptions { SpeedFactor = 1, HangTimeout = TimeSpan.FromSeconds(30), Faults = FaultScript.Parse("timeout@1"),
            ExposureOverhead = TimeSpan.Zero, StatusDelay = TimeSpan.Zero, Rendering = RenderingMode.Static };
        using var camera = new SimulatedCameraService(options);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));

        var watch = Stopwatch.StartNew();
        var result = await camera.CaptureAsync(Shot(), cts.Token);

        Assert.False(result.Success);
        Assert.Equal("Cancelled or timed out.", result.ErrorMessage);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
        Assert.True((await camera.GetStatusAsync()).IsConnected);            // the gate was released
    }

    [Fact]
    public async Task StatusFail_and_flaky_faults_take_the_link_down_for_status_calls()
    {
        var time = new ManualTimeProvider();
        using var scripted = new SimulatedCameraService(Instant(FaultScript.Parse("statusfail@2")), timeProvider: time);
        Assert.True((await scripted.GetStatusAsync()).IsConnected);
        var failed = await scripted.GetStatusAsync();
        Assert.False(failed.IsConnected);
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(failed.RawText));

        using var flaky = new SimulatedCameraService(Instant(FaultScript.Parse("flaky=1")));
        Assert.False((await flaky.GetStatusAsync()).IsConnected);
    }

    // ---- bulb and import -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Bulb_needs_the_bulb_mode_and_can_be_ended_early_while_the_frame_is_still_saved()
    {
        var options = new SimulationOptions { SpeedFactor = 1, StatusDelay = TimeSpan.Zero, SettingsDelay = TimeSpan.Zero,
            ExposureOverhead = TimeSpan.Zero, DownloadBase = TimeSpan.Zero, DownloadPerMegabyte = TimeSpan.Zero };
        using var camera = new SimulatedCameraService(options);
        var bulb = TimeSpan.FromSeconds(60);

        var notBulb = await camera.CaptureAsync(Shot(configure: b => b.Bulb = bulb));
        Assert.False(notBulb.Success);
        Assert.Contains("not on B", notBulb.ErrorMessage);
        Assert.False(camera.EndBulbExposureEarly());                         // nothing running

        camera.Control.Dial = ModeDial.Bulb;
        var running = camera.CaptureAsync(Shot("bulb", b => b.Bulb = bulb));
        var deadline = Stopwatch.StartNew();
        while (!camera.EndBulbExposureEarly())
        {
            Assert.True(deadline.Elapsed < TimeSpan.FromSeconds(10), "the bulb exposure never started");
            await Task.Delay(20);
        }

        var result = await running;
        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(File.Exists(result.FilePath));
        Assert.True(deadline.Elapsed < TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task A_cable_pulled_during_Bulb_fails_the_shot_at_once_as_a_lost_link()
    {
        var options = new SimulationOptions { SpeedFactor = 1, StatusDelay = TimeSpan.Zero, SettingsDelay = TimeSpan.Zero,
            ExposureOverhead = TimeSpan.Zero, DownloadBase = TimeSpan.Zero, DownloadPerMegabyte = TimeSpan.Zero };
        using var camera = new SimulatedCameraService(options);
        camera.Control.Dial = ModeDial.Bulb;

        var running = camera.CaptureAsync(Shot("bulb", b => b.Bulb = TimeSpan.FromMinutes(10)));
        var deadline = Stopwatch.StartNew();
        while (!camera.IsBulbExposureOpen)
        {
            Assert.True(deadline.Elapsed < TimeSpan.FromSeconds(10), "the bulb exposure never started");
            await Task.Delay(20);
        }

        options.Control.LinkDown = true;
        var result = await running.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(result.Success);
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(result.ErrorMessage));
    }

    [Fact]
    public void The_passive_volume_check_follows_the_cable_and_the_battery()
    {
        // Camera link (24 Nov 2026): Review and Rules ask only whether the camera's USB volume is there - the simulator's
        // cable and flat cells answer that, as on the body (no volume without PC mode). A scripted SCSI fault leaves it there.
        var options = Instant(pending: 0);
        using var camera = new SimulatedCameraService(options);
        Assert.True(camera.IsCameraVolumePresent());

        options.Control.LinkDown = true;
        Assert.False(camera.IsCameraVolumePresent());
        options.Control.LinkDown = false;
        Assert.True(camera.IsCameraVolumePresent());

        options.Control.Battery = 0;
        Assert.False(camera.IsCameraVolumePresent());
        Assert.Equal(0, camera.StatusCalls); // nothing was asked of the camera
    }

    [Fact]
    public async Task Import_downloads_at_most_four_frames_per_call_and_reports_what_is_left()
    {
        using var camera = new SimulatedCameraService(Instant(pending: 6));
        Assert.Equal(6, (await camera.GetStatusAsync()).PendingBuffers);

        var first = await camera.ImportPendingFramesAsync(new ImportRequest { OutputDirectory = _dir });
        Assert.True(first.Success);
        Assert.Equal(4, first.Frames.Count);
        Assert.Equal(2, first.LeftInCamera);

        var second = await camera.ImportPendingFramesAsync(new ImportRequest { OutputDirectory = _dir });
        Assert.Equal(2, second.Frames.Count);
        Assert.Equal(0, second.LeftInCamera);
        Assert.Equal(0, (await camera.GetStatusAsync()).PendingBuffers);
        Assert.Equal(6, Directory.GetFiles(_dir, "*.jpg").Length);
    }

    [Fact]
    public async Task Import_cancelled_midway_reports_the_frames_already_saved()
    {
        // Review 20 Nov 2026: frames written before the cancel were on disk and no longer "in the camera", but the result
        // listed none of them - the app never showed them. The real service returns the partial list.
        using var cts = new CancellationTokenSource();
        using var camera = new SimulatedCameraService(Instant(pending: 3), new CancellingFrameSource(cts, cancelOnCall: 3));

        var result = await camera.ImportPendingFramesAsync(new ImportRequest { OutputDirectory = _dir }, cts.Token);

        Assert.False(result.Success);
        Assert.Equal(2, result.Frames.Count);
        Assert.All(result.Frames, f => Assert.True(File.Exists(f.FilePath)));
        Assert.Equal(1, result.LeftInCamera);
        Assert.Empty(Directory.GetFiles(_dir, "*.part"));
    }

    [Fact]
    public async Task Import_into_an_unusable_folder_fails_with_a_result_instead_of_throwing()
    {
        var notAFolder = Path.Combine(_dir, "file.txt");
        File.WriteAllText(notAFolder, "x");
        using var camera = new SimulatedCameraService(Instant(pending: 1));

        var result = await camera.ImportPendingFramesAsync(new ImportRequest { OutputDirectory = notAFolder });

        Assert.False(result.Success);
        Assert.Equal(1, result.LeftInCamera);
    }

    /// <summary>Hands out the built-in frames and cancels <paramref name="cts"/> when asked for the n-th one.</summary>
    private sealed class CancellingFrameSource(CancellationTokenSource cts, int cancelOnCall) : ISimulatedFrameSource
    {
        private readonly EmbeddedFrameSource _inner = new();
        private int _calls;

        public SimulatedFrame NextJpeg(int offset)
        {
            if (++_calls == cancelOnCall)
            {
                cts.Cancel();
            }

            return _inner.NextJpeg(offset);
        }

        public SimulatedFrame? NextRaw(string extension, int offset) => null;
    }

    [Fact]
    public async Task Import_fault_fails_and_leaves_every_frame_in_the_camera()
    {
        using var camera = new SimulatedCameraService(Instant(FaultScript.Parse("importfail@1"), pending: 3));
        var result = await camera.ImportPendingFramesAsync(new ImportRequest { OutputDirectory = _dir });

        Assert.False(result.Success);
        Assert.Equal(3, result.LeftInCamera);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Every_operation_is_logged_with_the_simulator_banner()
    {
        using var camera = new SimulatedCameraService(Instant());
        var lines = new List<CameraLogEntry>();
        camera.LogEmitted += (_, e) => lines.Add(e);

        await camera.CaptureAsync(Shot());
        await camera.SetAeLockAsync(true);

        Assert.NotEmpty(lines);
        Assert.All(lines, l => Assert.Contains(SimulatedCameraService.Banner, l.Message));
    }

    [Fact]
    public async Task Simple_commands_succeed_while_connected_and_fail_while_the_link_is_down()
    {
        var time = new ManualTimeProvider();
        using var camera = new SimulatedCameraService(Instant(FaultScript.Parse("statusfail@1")), timeProvider: time);

        Assert.True(await camera.SetDriveModeAsync(DriveMode.Single));
        await camera.GetStatusAsync();                                       // scripted failure: link down
        Assert.False(await camera.PressGreenButtonAsync());
        Assert.False(await camera.TriggerAutoFocusAsync());

        time.Advance(TimeSpan.FromSeconds(5));
        Assert.True(await camera.PressGreenButtonAsync());
        Assert.True(await camera.TriggerAutoFocusAsync());
    }

    // ---- frame sources ---------------------------------------------------------------------------------------------

    [Fact]
    public void Built_in_frames_are_three_valid_jpegs()
    {
        var source = new EmbeddedFrameSource();
        var frames = Enumerable.Range(0, 3).Select(i => source.NextJpeg(0)).ToArray();

        Assert.Equal(3, frames.Select(f => f.SourceName).Distinct().Count());
        Assert.All(frames, f => Assert.True(ImageSignature.IsValid(CaptureFileFormat.Jpeg, f.Bytes, out _)));
        Assert.Null(source.NextRaw("pef", 0));
    }

    [Fact]
    public void Folder_source_uses_the_folders_files_in_name_order_and_falls_back_to_the_built_in_frames()
    {
        var folder = Path.Combine(_dir, "pics");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "b.jpg"), [0xFF, 0xD8, 2, 0xFF, 0xD9]);
        File.WriteAllBytes(Path.Combine(folder, "a.jpg"), [0xFF, 0xD8, 1, 0xFF, 0xD9]);
        var source = new FolderFrameSource(folder);

        Assert.Equal("a.jpg", source.NextJpeg(0).SourceName);
        Assert.Equal("b.jpg", source.NextJpeg(0).SourceName);
        Assert.Equal("a.jpg", source.NextJpeg(0).SourceName);
        Assert.Null(source.NextRaw("dng", 0));

        var missing = new FolderFrameSource(Path.Combine(_dir, "does-not-exist"));
        Assert.EndsWith(".jpg", missing.NextJpeg(0).SourceName, StringComparison.OrdinalIgnoreCase);
    }
}
