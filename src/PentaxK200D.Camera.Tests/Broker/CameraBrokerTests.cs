using System.IO.Pipes;
using Pentax.Pslr.Transport;
using PentaxK200D.Camera.Broker;
using PentaxK200D.Camera.Services;
using PentaxK200D.Core.Configuration;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Services;
using Xunit;

namespace PentaxK200D.Camera.Tests.Broker;

/// <summary>Audit F-07 / roadmap C2: the broker protocol over a real named pipe, with a fake camera service on the
/// broker side - no camera, no elevation, no second process.</summary>
public sealed class CameraBrokerTests
{
    [Fact]
    public async Task GetStatus_RoundTripsTheStatusAndAppliesTheAppsTimeout()
    {
        var fake = new FakeCameraService
        {
            Status = new CameraStatus
            {
                IsConnected = true, CameraModel = "PENTAX K200D", ExposureModeValue = ExposureMode.Manual, PendingBuffers = 2,
                BatteryRestRaw = 157, BatteryLoadRaw = 132,
                WhiteBalanceValue = WhiteBalanceMode.Tungsten, AeMeteringValue = AeMetering.Spot, FlashModeValue = FlashMode.Wireless,
                ColorSpaceValue = ColorSpace.AdobeRgb,
            }
        };
        await using var harness = await BrokerHarness.StartAsync(fake, timeoutSeconds: 42);

        var status = await harness.Client.GetStatusAsync();

        Assert.True(status.IsConnected);
        Assert.Equal(157, status.BatteryRestRaw);   // broker version 4: battery stage 3a reaches the non-elevated app
        Assert.Equal(132, status.BatteryLoadRaw);
        Assert.Equal(WhiteBalanceMode.Tungsten, status.WhiteBalanceValue);   // broker version 5: field-findings block 2
        Assert.Equal(AeMetering.Spot, status.AeMeteringValue);
        Assert.Equal(FlashMode.Wireless, status.FlashModeValue);
        Assert.Equal(ColorSpace.AdobeRgb, status.ColorSpaceValue);
        Assert.Equal("PENTAX K200D", status.CameraModel);
        Assert.Equal(ExposureMode.Manual, status.ExposureModeValue);
        Assert.Equal(2, status.PendingBuffers);
        Assert.Equal(42, harness.LastOptions?.TimeoutSeconds);
    }

    [Fact]
    public async Task TheDialAndSettingOutcomes_CrossTheBroker()
    {
        // Capture-process redesign, broker version 3: the new status fields and the per-setting outcomes survive the pipe.
        var fake = new FakeCameraService
        {
            Status = new CameraStatus { IsConnected = true, ModeDial = ModeDial.AutoPicture, ModeDialWire = 1, ExposureCompensationEv = 0.5, AutoIsoMax = 1600, LensReportsApertureRange = true }
        };
        await using var harness = await BrokerHarness.StartAsync(fake);

        var result = await harness.Client.ApplySettingsAsync(new CameraSettingsUpdate { ExposureCompensation = "+0.3" });

        Assert.Equal(ModeDial.AutoPicture, result.Status?.ModeDial);
        Assert.Equal(1, result.Status?.ModeDialWire);
        Assert.Equal(0.5, result.Status?.ExposureCompensationEv);
        Assert.Equal(1600, result.Status?.AutoIsoMax);
        Assert.True(result.Status?.LensReportsApertureRange);
        Assert.Equal(new SettingOutcome("EV", "+0.3", "+0.5", SettingOutcomeKind.Rounded), Assert.Single(result.SettingOutcomes));
    }

    [Fact]
    public async Task Capture_SendsTheRequestUnchanged_AndReturnsTheResult()
    {
        var fake = new FakeCameraService();
        await using var harness = await BrokerHarness.StartAsync(fake);
        var request = new CaptureRequest
        {
            OutputDirectory = @"D:\Session",
            OutputFilePrefix = "Slide_0007",
            ShutterSpeed = "1/125",
            Iso = "400",
            FileFormat = CaptureFileFormat.Pef,
            SaveJpegCompanion = true,
            BulbDuration = TimeSpan.FromSeconds(90.5),
            AutoFocusBeforeShot = true
        };

        var result = await harness.Client.CaptureAsync(request);

        Assert.True(result.Success);
        Assert.Equal(@"D:\Session\Slide_0007.pef", result.FilePath);
        var seen = Assert.IsType<CaptureRequest>(fake.LastCapture);
        Assert.Equal(request.OutputFilePrefix, seen.OutputFilePrefix);
        Assert.Equal(request.BulbDuration, seen.BulbDuration);
        Assert.Equal(CaptureFileFormat.Pef, seen.FileFormat);
        Assert.True(seen.SaveJpegCompanion && seen.AutoFocusBeforeShot);
    }

    [Fact]
    public async Task ACaptureIntoARefusedFolder_FailsBeforeTheServiceIsCalled()
    {
        var fake = new FakeCameraService();
        await using var harness = await BrokerHarness.StartAsync(fake, validate: folder => folder.Contains("Windows") ? "system folder" : null);

        var result = await harness.Client.CaptureAsync(new CaptureRequest { OutputDirectory = @"C:\Windows\x" });

        Assert.False(result.Success);
        Assert.Contains("system folder", result.ErrorMessage);
        Assert.Null(fake.LastCapture);
    }

    [Fact]
    public async Task AnImport_RoundTripsItsFramesAndCount()
    {
        var fake = new FakeCameraService();
        await using var harness = await BrokerHarness.StartAsync(fake, validate: _ => null);

        var result = await harness.Client.ImportPendingFramesAsync(new ImportRequest { OutputDirectory = @"D:\Shots", PreferredFormat = CaptureFileFormat.Pef });

        Assert.True(result.Success);
        var frame = Assert.Single(result.Frames);
        Assert.Equal(new ImportedFrame(3, @"D:\Shots\import.pef", CaptureFileFormat.Pef), frame);
        Assert.Equal(1, result.LeftInCamera);
        Assert.Equal(CaptureFileFormat.Pef, fake.LastImport?.PreferredFormat);
    }

    [Fact]
    public async Task AnImportIntoARefusedFolder_FailsBeforeTheServiceIsCalled()
    {
        var fake = new FakeCameraService();
        await using var harness = await BrokerHarness.StartAsync(fake, validate: _ => "system folder");

        var result = await harness.Client.ImportPendingFramesAsync(new ImportRequest { OutputDirectory = @"C:\Windows" });

        Assert.False(result.Success);
        Assert.Contains("system folder", result.ErrorMessage);
        Assert.Null(fake.LastImport);
    }

    [Fact]
    public async Task ATransportFailureOnTheBrokerSide_IsRethrownAsTheSameKind()
    {
        var fake = new FakeCameraService { SettingsFailure = new PentaxTransportException("No Pentax camera found.") };
        await using var harness = await BrokerHarness.StartAsync(fake);

        var ex = await Assert.ThrowsAsync<PentaxTransportException>(() => harness.Client.GetSettingsAsync());
        Assert.Equal("No Pentax camera found.", ex.Message);
    }

    [Fact]
    public async Task CancellingAClientCall_CancelsItOnTheBrokerSide()
    {
        var fake = new FakeCameraService { BlockStatusUntilCancelled = true };
        await using var harness = await BrokerHarness.StartAsync(fake);
        using var cancellation = new CancellationTokenSource();

        var call = harness.Client.GetStatusAsync(cancellation.Token);
        await fake.StatusStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        Assert.True(await fake.StatusCancelled.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task ACaptureStage_AndTheStageTimings_CrossThePipe()
    {
        // FR v1.0 FR-CAP-03 (21 Nov 2026): the app shows the stage while the elevated helper is still capturing.
        var fake = new FakeCameraService();
        await using var harness = await BrokerHarness.StartAsync(fake);
        var stage = new TaskCompletionSource<CaptureStage?>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Client.LogEmitted += (_, entry) => { if (entry.Stage is not null) { stage.TrySetResult(entry.Stage); } };

        var result = await harness.Client.CaptureAsync(new CaptureRequest { OutputDirectory = @"D:\Session" });

        Assert.Equal(CaptureStage.Downloading, await stage.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(new CaptureTimings(TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(4), TimeSpan.FromMilliseconds(200)), result.Timings);
    }

    [Fact]
    public async Task LogEntriesOfTheServiceReachTheClient()
    {
        var fake = new FakeCameraService { LogOnStatus = "Pentax.Pslr: read status..." };
        await using var harness = await BrokerHarness.StartAsync(fake);
        var received = new TaskCompletionSource<CameraLogEntry>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Client.LogEmitted += (_, entry) => received.TrySetResult(entry);

        await harness.Client.GetStatusAsync();

        var entry = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Pentax.Pslr: read status...", entry.Message);
    }

    [Fact]
    public async Task ADeclinedElevation_IsARefusal_AndIsNotAskedAgainUntilAllowed()
    {
        var launches = 0;
        var allow = false;
        using var client = new CameraBrokerClient(
            (_, _) => { launches++; return Task.FromResult(false); },
            new Options(15),
            mayPrompt: () => allow);

        var first = await client.GetStatusAsync();
        var second = await client.GetStatusAsync();
        var capture = await client.CaptureAsync(new CaptureRequest { OutputDirectory = "x" });

        Assert.False(first.IsConnected);
        Assert.Equal(CameraBrokerClient.ElevationDeclinedMessage, first.RawText);
        Assert.Equal(CameraFailureKind.Other, CameraFailureClassifier.Classify(capture.ErrorMessage));
        Assert.Equal(1, launches);

        allow = true;
        await client.GetStatusAsync();
        Assert.Equal(2, launches);
        Assert.False(second.IsConnected);
    }

    [Fact]
    public async Task WhenTheBrokerGoesAway_APendingCaptureFailsLikeACameraFailure()
    {
        var fake = new FakeCameraService { BlockCaptureUntilCancelled = true };
        var harness = await BrokerHarness.StartAsync(fake);

        var capture = harness.Client.CaptureAsync(new CaptureRequest { OutputDirectory = "x" });
        await fake.CaptureStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await harness.StopServerAsync();

        var result = await capture.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(result.Success);
        await harness.DisposeAsync();
    }

    [Fact]
    public async Task AHelperThatNeverSaysHello_FailsWithinTheTimeout_AndThePipeIsClosed()
    {
        // Review 20 Nov 2026: the Hello read had no timeout and held the connect lock, so a silent helper froze every
        // later camera call; a failing Hello read also leaked the pipe.
        var silent = new SilentStream();
        using var client = new CameraBrokerClient(
            (_, _) => Task.FromResult(true),
            new Options(15),
            connectToPipe: (_, _) => Task.FromResult<Stream>(silent),
            helloTimeout: TimeSpan.FromMilliseconds(200));

        var status = await client.GetStatusAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(status.IsConnected);
        Assert.True(silent.Disposed);
    }

    [Fact]
    public async Task APipeThatRefusesThisUser_IsAPhotographerFacingFailure_NotARawException()
    {
        // Release audit 27.11.2026 B1: the helper's pipe ACL refusing the app's user surfaced as a raw
        // UnauthorizedAccessException on every camera call.
        using var client = new CameraBrokerClient(
            (_, _) => Task.FromResult(true),
            new Options(15),
            connectToPipe: (_, _) => throw new UnauthorizedAccessException("Access to the path is denied."));

        var status = await client.GetStatusAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var capture = await client.CaptureAsync(new CaptureRequest { OutputDirectory = "x" }).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(status.IsConnected);
        Assert.Equal(CameraBrokerClient.ConnectionRefusedMessage, status.RawText);
        Assert.False(capture.Success);
        Assert.Equal(CameraBrokerClient.ConnectionRefusedMessage, capture.ErrorMessage);
        Assert.Contains("restart", CameraBrokerClient.ConnectionRefusedMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AHelloReadThatThrows_ClosesThePipe()
    {
        var broken = new SilentStream { ThrowOnRead = true };
        using var client = new CameraBrokerClient(
            (_, _) => Task.FromResult(true),
            new Options(15),
            connectToPipe: (_, _) => Task.FromResult<Stream>(broken));

        var status = await client.GetStatusAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(status.IsConnected);
        Assert.True(broken.Disposed);
    }

    [Fact]
    public async Task CloseShutterNow_ReturnsWithinItsBound_WhenTheHelperDoesNotAnswer()
    {
        // Review 20 Nov 2026: the 3 s timeout only sent a Cancel; the synchronous call (UI thread) still waited for an
        // answer that a hung helper never gives - the app froze in the middle of a Bulb exposure.
        var fake = new FakeCameraService { EndBulbDelay = TimeSpan.FromSeconds(12) };
        await using var harness = await BrokerHarness.StartAsync(fake);
        await harness.Client.GetStatusAsync(); // connects the pipe; EndBulb never launches the helper

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var ended = await Task.Run(harness.Client.EndBulbExposureEarly).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.False(ended);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }

    // ---- audit K7: a helper that is alive but stuck must not freeze a short call for ever --------------------------------------------

    [Fact]
    public async Task AStuckHelper_FailsAShortCallWithinTheSafetyBound_AndCancelsTheRequest()
    {
        var fake = new FakeCameraService { BlockStatusUntilCancelled = true };
        await using var harness = await BrokerHarness.StartAsync(fake, answerTimeout: TimeSpan.FromMilliseconds(400));

        var status = await harness.Client.GetStatusAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(status.IsConnected);
        Assert.StartsWith("The camera helper is not answering", status.RawText);
        Assert.True(await fake.StatusCancelled.Task.WaitAsync(TimeSpan.FromSeconds(10)));   // the helper was told to give up too
    }

    [Fact]
    public async Task AShortCallThatIsStuck_MapsToTheUsualFailureOfItsKind()
    {
        var fake = new FakeCameraService { BlockStatusUntilCancelled = true };
        await using var harness = await BrokerHarness.StartAsync(fake, answerTimeout: TimeSpan.FromMilliseconds(300));
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(CameraBrokerClient.HelperNotAnsweringMessage));

        var status = await harness.Client.GetStatusAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(status.IsConnected);
    }

    [Fact]
    public async Task WhileACaptureRuns_AShortCallIsNotCutShort()
    {
        // A short call waits behind a long exposure on the helper (it serves one request at a time) - it must not time out there.
        var fake = new FakeCameraService { BlockCaptureUntilCancelled = true };
        await using var harness = await BrokerHarness.StartAsync(fake, answerTimeout: TimeSpan.FromMilliseconds(200));

        using var cancel = new CancellationTokenSource();
        var capture = harness.Client.CaptureAsync(new CaptureRequest { OutputDirectory = "x" }, cancel.Token);
        await fake.CaptureStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var status = harness.Client.GetStatusAsync();
        await Task.Delay(900);

        if (status.IsCompleted)
        {
            // the helper answered it meanwhile: fine, as long as it was not the safety bound that ended it
            Assert.False((await status).RawText?.StartsWith("The camera helper is not answering", StringComparison.Ordinal) is true,
                "a short call made during a capture was cut short");
        }

        cancel.Cancel();
        try { await capture.WaitAsync(TimeSpan.FromSeconds(10)); } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task AThrowingLogSubscriber_DoesNotLeaveLaterCallsHanging()
    {
        // Review 20 Nov 2026: an exception the reader loop did not list ended it without dropping the connection, so every
        // later call waited for a response no reader would deliver.
        var fake = new FakeCameraService { LogOnStatus = "Pentax.Pslr: read status..." };
        await using var harness = await BrokerHarness.StartAsync(fake);
        harness.Client.LogEmitted += (_, _) => throw new InvalidOperationException("subscriber bug");

        var first = await harness.Client.GetStatusAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var second = await harness.Client.GetStatusAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.NotNull(first);
        Assert.NotNull(second);
    }

    /// <summary>A pipe whose reads never complete (until cancelled) or throw at once.</summary>
    private sealed class SilentStream : Stream
    {
        public bool Disposed { get; private set; }

        public bool ThrowOnRead { get; init; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) { }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (ThrowOnRead)
            {
                throw new IOException("pipe broken");
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class Options(int timeoutSeconds) : ICameraConnectionOptionsProvider
    {
        public CameraConnectionOptions GetCurrent() => new() { TimeoutSeconds = timeoutSeconds, OutputDirectory = @"D:\Out" };
    }

    private sealed class BrokerHarness : IAsyncDisposable
    {
        private readonly CancellationTokenSource _serverStop = new();
        private NamedPipeServerStream? _server;
        private Task? _serverTask;

        public CameraBrokerClient Client { get; private set; } = null!;

        public CameraConnectionOptions? LastOptions { get; private set; }

        public static async Task<BrokerHarness> StartAsync(ICameraService service, int timeoutSeconds = 15, Func<string, string?>? validate = null, TimeSpan? answerTimeout = null)
        {
            var harness = new BrokerHarness();
            harness.Client = new CameraBrokerClient(
                (pipeName, _) =>
                {
                    harness._server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    var server = harness._server;
                    harness._serverTask = Task.Run(async () =>
                    {
                        await server.WaitForConnectionAsync(harness._serverStop.Token);
                        await CameraBrokerServer.RunAsync(server, service, o => harness.LastOptions = o, harness._serverStop.Token, validate);
                    });
                    return Task.FromResult(true);
                },
                new Options(timeoutSeconds),
                answerTimeout: answerTimeout);
            await Task.CompletedTask;
            return harness;
        }

        public async Task StopServerAsync()
        {
            _serverStop.Cancel();
            if (_serverTask is not null)
            {
                try
                {
                    await _serverTask;
                }
                catch (OperationCanceledException)
                {
                }
            }

            _server?.Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await StopServerAsync();
            _serverStop.Dispose();
        }
    }

    private sealed class FakeCameraService : ICameraService
    {
        public CameraStatus Status { get; init; } = new() { IsConnected = true };

        public Exception? SettingsFailure { get; init; }

        public bool BlockStatusUntilCancelled { get; init; }

        public bool BlockCaptureUntilCancelled { get; init; }

        public string? LogOnStatus { get; init; }

        public CaptureRequest? LastCapture { get; private set; }

        public ImportRequest? LastImport { get; private set; }

        public Task<ImportResult> ImportPendingFramesAsync(ImportRequest request, CancellationToken cancellationToken = default)
        {
            LastImport = request;
            return Task.FromResult(new ImportResult
            {
                Success = true,
                Frames = [new ImportedFrame(3, Path.Combine(request.OutputDirectory, "import.pef"), CaptureFileFormat.Pef)],
                LeftInCamera = 1
            });
        }

        public TaskCompletionSource StatusStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> StatusCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource CaptureStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public event EventHandler<CameraLogEntry>? LogEmitted;

        public async Task<CameraStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            if (LogOnStatus is not null)
            {
                LogEmitted?.Invoke(this, new CameraLogEntry(DateTimeOffset.Now, CameraLogLevel.Info, LogOnStatus));
            }

            if (BlockStatusUntilCancelled)
            {
                StatusStarted.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    StatusCancelled.TrySetResult(true);
                    throw;
                }
            }

            return Status;
        }

        public Task<CameraSettings> GetSettingsAsync(CancellationToken cancellationToken = default) =>
            SettingsFailure is { } failure ? Task.FromException<CameraSettings>(failure) : Task.FromResult(new CameraSettings());

        public async Task<CaptureResult> CaptureAsync(CaptureRequest request, CancellationToken cancellationToken = default)
        {
            LastCapture = request;
            if (BlockCaptureUntilCancelled)
            {
                CaptureStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            LogEmitted?.Invoke(this, new CameraLogEntry(DateTimeOffset.Now, CameraLogLevel.Info, "Downloading") { Stage = CaptureStage.Downloading });
            return new CaptureResult
            {
                Success = true,
                FilePath = Path.Combine(request.OutputDirectory, request.OutputFilePrefix + ".pef"),
                Timings = new CaptureTimings(TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(4), TimeSpan.FromMilliseconds(200))
            };
        }

        public TimeSpan EndBulbDelay { get; init; }

        public bool EndBulbExposureEarly()
        {
            Thread.Sleep(EndBulbDelay);
            return true;
        }

        public Task<CameraSettingsResult> ApplySettingsAsync(CameraSettingsUpdate update, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CameraSettingsResult
            {
                Success = true,
                Status = Status,
                SettingOutcomes = [new SettingOutcome("EV", "+0.3", "+0.5", SettingOutcomeKind.Rounded)]
            });

        public Task<bool> SetDriveModeAsync(DriveMode mode, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> SetFlashModeAsync(FlashMode mode, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> SetWhiteBalanceAsync(WhiteBalanceMode mode, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> SetAutoFocusModeAsync(AutoFocusMode mode, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> SetAeMeteringAsync(AeMetering mode, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> SetColorSpaceAsync(ColorSpace colorSpace, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> SetAfPointSelectAsync(AutoFocusPointSelect mode, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> SetAfPointAsync(AfPoint point, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> PressGreenButtonAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> TriggerAutoFocusAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> SetAeLockAsync(bool locked, CancellationToken cancellationToken = default) => Task.FromResult(locked);

        public Task<bool> PressDustRemovalAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
    }
}
