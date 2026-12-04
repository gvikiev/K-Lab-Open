using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using Pentax.Pslr.Commands;
using Pentax.Pslr.Diagnostics;
using Pentax.Pslr.Models;
using Pentax.Pslr.Protocol;
using Pentax.Pslr.Transport;
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Configuration;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Services;

/// <summary>The connection: one serialised operation at a time, the idle window, reconnecting, the time budget of an operation.</summary>
public sealed partial class PentaxPslrCameraService
{
    private async Task<bool> RunSettingAsync(Func<PentaxCamera, CancellationToken, Task<byte>> action, string operationName, CancellationToken cancellationToken)
    {
        try
        {
            var outcome = await WithCameraAsync((camera, ct) => action(camera, ct), operationName, cancellationToken).ConfigureAwait(false);
            return outcome == 0x00;
        }
        catch (Exception ex) when (ex is PentaxTransportException or PentaxProtocolException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <param name="extraBudget">Added to the base timeout - the exposure and download allowance of a capture
    /// (audit 15 Nov 2026 F-01).</param>
    /// <param name="logProgress">False for the plain status read, which the optional 2 s auto-refresh calls
    /// continuously: its "start"/"ok" lines used to flood the Log page (F-05). A status read that fails after
    /// connecting is still logged; a failed connect is not (see below). The protocol trace file is unaffected.</param>
    private async Task<T> WithCameraAsync<T>(
        Func<PentaxCamera, CancellationToken, Task<T>> action,
        string operationName,
        CancellationToken cancellationToken,
        TimeSpan extraBudget = default,
        bool logProgress = true)
    {
        if (logProgress)
        {
            Log(CameraLogLevel.Info, $"Pentax.Pslr: {operationName}...");
        }

        // F-02: queue for the camera first and only then start this operation's own clock. The timeout used to
        // be armed before the wait, so an operation queued behind a long capture (or a Bulb exposure) spent its
        // budget in the queue and could reach the camera with an almost-expired token.
        await _cameraLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var options = _optionsProvider.GetCurrent();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(OperationBudget(options.TimeoutSeconds, extraBudget, _baseBudgetOverride));

            PentaxCamera camera;
            try
            {
                (_, camera) = await GetOrOpenConnectionAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (logProgress && ex is PentaxTransportException or PentaxProtocolException or OperationCanceledException)
            {
                // A failed connect used to leave only the "...start" line behind. The status read stays silent
                // here (logProgress: false): with no camera attached the auto-refresh would otherwise log this
                // on every tick, and its caller already shows "Camera not responding" from the result.
                Log(CameraLogLevel.Error, ex is OperationCanceledException
                    ? $"Pentax.Pslr: {operationName}: cancelled/timed out while connecting."
                    : $"Pentax.Pslr: {operationName}: {ex.Message}");
                throw;
            }

            try
            {
                var result = await action(camera, timeoutCts.Token).ConfigureAwait(false);
                if (logProgress)
                {
                    Log(CameraLogLevel.Info, $"Pentax.Pslr: {operationName}: ok.");
                }

                return result;
            }
            catch (Exception ex) when (ex is PentaxTransportException or PentaxProtocolException or OperationCanceledException)
            {
                Log(CameraLogLevel.Error, ex is OperationCanceledException
                    ? $"Pentax.Pslr: {operationName}: cancelled/timed out."
                    : $"Pentax.Pslr: {operationName}: {ex.Message}");
                Debug.WriteLine(ex.ToString());

                // The connection may now be in a bad state (that's often exactly why this threw) - close it
                // immediately (audit P0-1's TryDisconnectAsync, on its own short-lived token - not
                // timeoutCts, which may already be cancelled/expired by the time we get here) rather than
                // handing a possibly-broken connection to the next call.
                await CloseActiveConnectionAsync().ConfigureAwait(false);
                throw;
            }
            finally
            {
                // Whatever happened above, a connection that's still open must always get its idle clock
                // (re)started - an exception type not specifically handled above must never leave it open
                // with no idle-disconnect scheduled at all.
                if (_closeConnectionAfterOperation)
                {
                    _closeConnectionAfterOperation = false;
                    await CloseActiveConnectionAsync().ConfigureAwait(false);
                }
                else if (_activeConnection is not null)
                {
                    ScheduleIdleDisconnect();
                }
            }
        }
        finally
        {
            _cameraLock.Release();
        }
    }

    /// <summary>Returns the kept-alive connection if one is open, otherwise opens a fresh one. Caller must
    /// already hold <see cref="_cameraLock"/>.</summary>
    private async Task<(IPentaxTransport Transport, PentaxCamera Camera)> GetOrOpenConnectionAsync(CancellationToken cancellationToken)
    {
        if (_activeConnection is { } existing)
        {
            return existing;
        }

        var transport = _transportFactory();
        var camera = new PentaxCamera(transport, _profile, _tracer);
        try
        {
            await camera.ConnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // A handshake that failed part-way used to leak the transport's open volume handle (audit 15 Nov 2026
            // F-11) - nothing ever held a reference to it again. Only the handle is released here: whether to
            // also send PentaxCamera.TryDisconnectAsync after a handshake that got past Set Connect Mode is a
            // change to what goes over the wire, left for a hardware session (see the remediation report).
            await transport.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        var connection = (transport, camera);
        _activeConnection = connection;
        ReportOtherCameras(transport);
        return connection;
    }

    private string? _reportedOtherCameras;

    /// <summary>FR v1.0 FR-CON-07 (21 Nov 2026): a second Pentax volume is named once, in the log, with the one in use - not on
    /// every reconnect of the idle window.</summary>
    private void ReportOtherCameras(object transport)
    {
        if (transport is not WindowsScsiTransport { DriveLetter: not '\0' } windows)
        {
            return;
        }

        var warning = OtherCameraWarning(windows.DriveLetter, windows.OtherPentaxVolumes);
        if (warning is not null && warning != _reportedOtherCameras)
        {
            Log(CameraLogLevel.Warning, warning);
        }

        _reportedOtherCameras = warning;
    }

    internal static string? OtherCameraWarning(char used, IReadOnlyList<char> others) =>
        others.Count == 0
            ? null
            : $"Another Pentax camera or drive is attached ({string.Join(", ", others.Select(l => l + ":"))}). This app works with one "
              + $"camera at a time and uses the one on {used}: - unplug the other to be sure which body you are controlling.";

    /// <summary>(Re)starts the idle-disconnect countdown. Caller must already hold <see cref="_cameraLock"/>.</summary>
    private void ScheduleIdleDisconnect()
    {
        _lastActivityUtc = DateTime.UtcNow;
        _idleDisconnectTimer ??= new Timer(_ => _ = CloseActiveConnectionIfStillIdleAsync());
        _idleDisconnectTimer.Change(IdleDisconnectDelay, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Timer callback: acquires the lock itself (it runs on the thread pool, independently of
    /// whatever else might be using the camera right now) and re-checks elapsed idle time before closing -
    /// a newer call may have reused the connection and rescheduled between this firing and it getting the
    /// lock, in which case this is a no-op and the newer schedule's own firing handles it later.</summary>
    private async Task CloseActiveConnectionIfStillIdleAsync()
    {
        await _cameraLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_activeConnection is null || DateTime.UtcNow - _lastActivityUtc < IdleDisconnectDelay)
            {
                return;
            }

            await CloseActiveConnectionAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"PentaxPslrCameraService: idle disconnect failed: {ex}");
        }
        finally
        {
            _cameraLock.Release();
        }
    }

    /// <summary>Caller must already hold <see cref="_cameraLock"/>.</summary>
    private async Task CloseActiveConnectionAsync()
    {
        if (_activeConnection is not { } connection)
        {
            return;
        }

        _activeConnection = null;
        using var cleanupCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await connection.Camera.TryDisconnectAsync(cleanupCts.Token).ConfigureAwait(false);
        await connection.Camera.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>The transport's CHECK CONDITION (ScsiStatus 0x02) - the one failure seen to clear on its own a second later
    /// (field run 21 Nov 2026).</summary>
    internal static bool IsTransientCheckCondition(PentaxTransportException ex) =>
        ex.Message.StartsWith("SCSI command failed with status 0x02", StringComparison.OrdinalIgnoreCase);

    /// <summary>How long to leave the body alone before the one reconnect after a CHECK CONDITION (TRACE: the next
    /// connection about 1 s later worked).</summary>
    internal static TimeSpan TransientReconnectDelay { get; set; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>Closes the current connection and opens a fresh one, inside an operation that already holds
    /// <see cref="_cameraLock"/>.</summary>
    private async Task<PentaxCamera> ReconnectAsync(CancellationToken cancellationToken)
    {
        await CloseActiveConnectionAsync().ConfigureAwait(false);
        await Task.Delay(TransientReconnectDelay, cancellationToken).ConfigureAwait(false);
        var (_, camera) = await GetOrOpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return camera;
    }

    /// <summary>Base budget for one camera operation - unchanged from before F-01 (TimeoutSeconds floored at 15,
    /// plus 30 s) - plus <paramref name="extraBudget"/>.</summary>
    internal static TimeSpan OperationBudget(int timeoutSeconds, TimeSpan extraBudget, TimeSpan? baseOverride = null)
    {
        var baseBudget = baseOverride ?? TimeSpan.FromSeconds(Math.Max(timeoutSeconds, 15) + 30);
        return baseBudget + (extraBudget > TimeSpan.Zero ? extraBudget : TimeSpan.Zero);
    }

    /// <summary>Set when a post-save step failed: the connection may be broken, so it is closed when the operation ends
    /// instead of being kept for the idle window (review 20 Nov 2026).</summary>
    private bool _closeConnectionAfterOperation;
}
