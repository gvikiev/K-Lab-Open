using System.IO;
using Pentax.Pslr.Diagnostics;
using Pentax.Pslr.Transport;
using PentaxK200D.Camera.Services;
using PentaxK200D.Core.Configuration;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Tests;

/// <summary>
/// Regression tests for the 15 November 2026 audit remediation (audit/15November2026_Remediation.md): the
/// operation budget vs long exposures (F-01), arming the timeout only after the camera lock (F-02), quiet
/// status polling in the Log page (F-05), the non-blocking trace file (P-01), and filename sanitizing (P-09).
/// </summary>
public class OperationBudgetTests
{
    [Fact]
    public void BaseBudget_IsUnchangedFromBeforeF01()
    {
        Assert.Equal(TimeSpan.FromSeconds(45), PentaxPslrCameraService.OperationBudget(15, TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromSeconds(45), PentaxPslrCameraService.OperationBudget(5, TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromSeconds(90), PentaxPslrCameraService.OperationBudget(60, TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromSeconds(45), PentaxPslrCameraService.OperationBudget(15, TimeSpan.FromSeconds(-3)));
    }

    [Fact]
    public void LongBulbExposure_ExtendsTheBudgetPastTheExposure()
    {
        var bulb = TimeSpan.FromMinutes(10);
        var exposure = PentaxPslrCameraService.ExpectedExposure(bulb, hasShutterSpeed: false, 0, 0);
        var extra = PentaxPslrCameraService.CaptureExtraBudget(exposure, CaptureFileFormat.Pef, saveJpegCompanion: true);

        var budget = PentaxPslrCameraService.OperationBudget(15, extra);

        Assert.Equal(bulb, exposure);
        // The old flat 45 s budget would have cancelled this exposure 45 s in.
        Assert.True(budget > bulb + TimeSpan.FromSeconds(45));
    }

    [Theory]
    [InlineData(30, 1, 30.0)]
    [InlineData(1, 250, 0.004)]
    [InlineData(13, 10, 1.3)]
    public void TimedShutterSpeed_IsTheExpectedExposure(int nominator, int denominator, double seconds)
    {
        var exposure = PentaxPslrCameraService.ExpectedExposure(null, hasShutterSpeed: true, nominator, denominator);
        Assert.Equal(seconds, exposure.TotalSeconds, precision: 6);
    }

    [Fact]
    public void UnknownShutterSpeed_AssumesTheSlowestTimedExposure()
    {
        Assert.Equal(PentaxPslrCameraService.SlowestTimedExposure,
            PentaxPslrCameraService.ExpectedExposure(null, hasShutterSpeed: false, 0, 0));
    }

    [Fact]
    public void DownloadAllowance_OnlyForRawAndTheCompanion()
    {
        var jpeg = PentaxPslrCameraService.CaptureExtraBudget(TimeSpan.Zero, CaptureFileFormat.Jpeg, saveJpegCompanion: false);
        var raw = PentaxPslrCameraService.CaptureExtraBudget(TimeSpan.Zero, CaptureFileFormat.Dng, saveJpegCompanion: false);
        var rawPlus = PentaxPslrCameraService.CaptureExtraBudget(TimeSpan.Zero, CaptureFileFormat.Dng, saveJpegCompanion: true);

        Assert.Equal(TimeSpan.Zero, jpeg);
        Assert.True(raw > jpeg);
        Assert.True(rawPlus > raw);
    }

    [Fact]
    public void BufferWait_KeepsItsOriginalBound_AndGrowsWithTheExposure()
    {
        Assert.Equal(100, PentaxPslrCameraService.BufferPollsFor(TimeSpan.Zero));
        // 30 s at the unchanged 200 ms cadence = 150 extra polls.
        Assert.Equal(250, PentaxPslrCameraService.BufferPollsFor(TimeSpan.FromSeconds(30)));
    }
}

public class CameraLockTimeoutTests
{
    [Fact]
    public async Task QueuedOperation_GetsItsFullBudget_AfterTheLockIsFree()
    {
        // F-02: the first operation holds the camera lock for ~600 ms; the second's own 300 ms budget must start
        // only once it actually gets the lock, so it reaches the transport with a live token instead of being
        // reported as "Cancelled or timed out" for time spent queueing.
        var created = 0;
        var service = new PentaxPslrCameraService(
            new FixedOptions(),
            NullPslrTracer.Instance,
            () => Interlocked.Increment(ref created) == 1
                ? new ScriptedTransport(TimeSpan.FromMilliseconds(600), "first camera gone")
                : new ScriptedTransport(TimeSpan.Zero, "no camera"),
            baseBudgetOverride: TimeSpan.FromMilliseconds(300));

        var first = service.GetStatusAsync();
        await Task.Delay(50);
        var second = service.GetStatusAsync();

        var firstStatus = await first;
        var secondStatus = await second;

        Assert.False(firstStatus.IsConnected);
        Assert.Equal("first camera gone", firstStatus.RawText);
        Assert.False(secondStatus.IsConnected);
        Assert.Equal("no camera", secondStatus.RawText);
    }

    [Fact]
    public async Task FailedStatusRead_LogsTheError_ButNotTheRoutineStartLine()
    {
        // F-05: the auto-refresh calls GetStatusAsync every 2 s; only failures should reach the Log page.
        var service = new PentaxPslrCameraService(
            new FixedOptions(), NullPslrTracer.Instance, () => new ScriptedTransport(TimeSpan.Zero, "no camera"), null);
        var entries = new List<CameraLogEntry>();
        service.LogEmitted += (_, entry) => entries.Add(entry);

        await service.GetStatusAsync();

        Assert.DoesNotContain(entries, e => e.Message.EndsWith("get status...", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FailedHandshake_DisposesTheTransport()
    {
        // F-11: a connect that fails used to leave the transport (an open volume handle) unreferenced and open.
        var transport = new ScriptedTransport(TimeSpan.Zero, "no camera", connectSucceeds: true);
        var service = new PentaxPslrCameraService(new FixedOptions(), NullPslrTracer.Instance, () => transport, null);

        var status = await service.GetStatusAsync();

        Assert.False(status.IsConnected);
        Assert.True(transport.Disposed);
    }

    private sealed class FixedOptions : ICameraConnectionOptionsProvider
    {
        public CameraConnectionOptions GetCurrent() => new() { TimeoutSeconds = 15, OutputDirectory = Path.GetTempPath() };
    }

    /// <summary>ConnectAsync waits <paramref name="connectDelay"/> (ignoring cancellation, like a blocking
    /// drive scan), then fails with <paramref name="failure"/> - unless <paramref name="connectSucceeds"/>, in
    /// which case the first exchange of the handshake fails instead. A cancelled token is honoured up front,
    /// the way Task.Run(..., token) skips work that never started.</summary>
    private sealed class ScriptedTransport(TimeSpan connectDelay, string failure, bool connectSucceeds = false) : IPentaxTransport
    {
        public bool IsConnected { get; private set; }

        public bool Disposed { get; private set; }

        public async Task ConnectAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (connectDelay > TimeSpan.Zero)
            {
                await Task.Delay(connectDelay, CancellationToken.None);
            }

            if (!connectSucceeds)
            {
                throw new PentaxTransportException(failure);
            }

            IsConnected = true;
        }

        public Task ScsiWriteAsync(ReadOnlyMemory<byte> cdb, ReadOnlyMemory<byte> data, CancellationToken cancellationToken) =>
            throw new PentaxTransportException(failure);

        public Task<byte[]> ScsiReadAsync(ReadOnlyMemory<byte> cdb, int length, CancellationToken cancellationToken) =>
            throw new PentaxTransportException(failure);

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            IsConnected = false;
            return ValueTask.CompletedTask;
        }
    }
}

public class FileTraceLoggerTests
{
    [Fact]
    public void Trace_IsWrittenInOrder_AndFlushedByDispose()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PentaxK200D.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            string path;
            using (var logger = new FileTraceLogger(directory))
            {
                Assert.True(logger.IsEnabled);
                path = logger.LogFilePath!;
                for (var i = 0; i < 200; i++)
                {
                    logger.Trace($"line {i}");
                }
            }

            var lines = File.ReadAllLines(path);
            Assert.Equal(200, lines.Length);
            Assert.EndsWith("line 0", lines[0], StringComparison.Ordinal);
            Assert.EndsWith("line 199", lines[^1], StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void Dispose_WritesEveryQueuedLine_EvenWhenThePumpNeverGotToRun()
    {
        // 22 Nov 2026: under a busy thread pool (the full test run) the pump task may not start before Dispose's
        // drain timeout - the file then ended up empty. Dispose must write what was queued itself.
        var directory = Path.Combine(Path.GetTempPath(), "PentaxK200D.Tests", Guid.NewGuid().ToString("N"));
        var neverStarts = new TaskCompletionSource();
        try
        {
            string path;
            using (var logger = new FileTraceLogger(directory, TimeSpan.FromMilliseconds(50), neverStarts.Task))
            {
                path = logger.LogFilePath!;
                for (var i = 0; i < 200; i++)
                {
                    logger.Trace($"line {i}");
                }
            }

            var lines = File.ReadAllLines(path);
            Assert.Equal(200, lines.Length);
            Assert.EndsWith("line 0", lines[0], StringComparison.Ordinal);
            Assert.EndsWith("line 199", lines[^1], StringComparison.Ordinal);
        }
        finally
        {
            neverStarts.TrySetResult();
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void Trace_ReturnsWithoutWaitingForTheDisk_AndIsDisabledAfterDispose()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PentaxK200D.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new FileTraceLogger(directory);
            logger.Trace("before dispose");
            logger.Dispose();

            Assert.False(logger.IsEnabled);
            logger.Trace("after dispose"); // must not throw
            logger.Dispose(); // idempotent
            Assert.Contains("before dispose", File.ReadAllText(logger.LogFilePath!), StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}

public class SanitizeSearchValuesTests
{
    [Fact]
    public void StripsEveryCharacterWindowsRejects_KeepsTheRest()
    {
        var input = "ok" + new string(Path.GetInvalidFileNameChars()) + "done";
        Assert.Equal("okdone", PentaxPslrCameraService.SanitizeFileNamePrefix(input));
    }
}
