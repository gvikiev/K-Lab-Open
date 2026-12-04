using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using Pentax.Pslr.Protocol;
using Pentax.Pslr.Transport;
using PentaxK200D.Core.Configuration;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Broker;

/// <summary>
/// Audit F-07 / roadmap C2: the app's <see cref="ICameraService"/> when the app runs without administrator rights. Each
/// call is forwarded over a named pipe to the elevated camera broker process, which owns the SCSI pass-through.
/// <para>
/// The broker is started on the first camera call (Windows asks for consent once - UAC) through the
/// <c>launchBroker</c> delegate the app supplies, and again after it has gone away. If the prompt is declined, calls
/// fail like a refused camera call ("Access denied to the camera: …", never a lost link) and no new prompt is shown
/// until <c>mayPrompt</c> allows it again (the app allows it for user-started actions) - an automatic status
/// re-check must not keep popping up UAC.
/// </para>
/// <para>
/// Failures that are the broker's own (not started, pipe broken) are mapped to the same outcomes the in-process
/// service produces for a camera failure: a disconnected status, a failed capture/apply result, <c>false</c> for a
/// setting - so nothing above this class has to know that a second process exists.
/// </para>
/// </summary>
public sealed class CameraBrokerClient : ICameraService, IDisposable
{
    /// <summary>Message the client produces when the broker was not started. Starts with the transport's own
    /// "Access denied to the camera" so <see cref="CameraFailureClassifier"/> reads it as a refusal, not a lost link.</summary>
    public const string ElevationDeclinedMessage =
        "Access denied to the camera: the camera helper needs administrator rights and was not started (the Windows prompt was declined). "
        + "Use Refresh or Check again to be asked again.";

    /// <summary>Release audit 27.11.2026 B1: the helper's pipe refused this Windows user (its ACL admits only the user the
    /// app named at launch). Never a raw <see cref="UnauthorizedAccessException"/>.</summary>
    public const string ConnectionRefusedMessage =
        "The camera helper refused this Windows user's connection. Restart K-Lab and try again.";

    public const string BrokerLostMessage =
        "The camera helper process stopped unexpectedly. The next camera action starts it again.";

    /// <summary>Audit K7: a short call (status, settings, a setting, AF, AE lock) got no answer within the safety bound - the helper
    /// is alive but stuck. Starts like a lost link for <see cref="CameraFailureClassifier"/>.</summary>
    public const string HelperNotAnsweringMessage =
        "The camera helper is not answering. Close K-Lab and start it again; if the camera stays silent, switch it off and on.";

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(90);

    /// <summary>Audit K7: how long a short call may wait for the helper's answer. A safety ceiling, not a camera timeout - the camera's own
    /// SCSI timeouts are far shorter. Not applied while a capture or an import runs: the helper then serves one request at a time and a
    /// short call legitimately waits behind it (a Bulb exposure can take an hour).</summary>
    private static readonly TimeSpan DefaultAnswerTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan EndBulbTimeout = TimeSpan.FromSeconds(3);

    private readonly Func<string, CancellationToken, Task<bool>> _launchBroker;
    private readonly ICameraConnectionOptionsProvider _optionsProvider;
    private readonly Func<bool> _mayPrompt;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<BrokerMessage>> _pending = new();

    private Stream? _pipe;
    private CancellationTokenSource? _readerCancellation;
    private long _nextId;
    private int _longCalls;
    private bool _declined;
    private bool _disposed;

    /// <param name="launchBroker">Starts the broker process listening on the given pipe name; false when the user
    /// declined the elevation prompt.</param>
    /// <param name="optionsProvider">The app's connection options (timeout), sent with every call.</param>
    /// <param name="mayPrompt">Whether a declined elevation may be asked again now (e.g. a user-started action).</param>
    /// <param name="connectToPipe">Test seam: connects to an already running server instead of a real named pipe.</param>
    public CameraBrokerClient(
        Func<string, CancellationToken, Task<bool>> launchBroker,
        ICameraConnectionOptionsProvider optionsProvider,
        Func<bool>? mayPrompt = null,
        Func<string, CancellationToken, Task<Stream>>? connectToPipe = null,
        TimeSpan? helloTimeout = null,
        TimeSpan? answerTimeout = null)
    {
        _helloTimeout = helloTimeout ?? ConnectTimeout;
        _answerTimeout = answerTimeout ?? DefaultAnswerTimeout;
        _launchBroker = launchBroker;
        _optionsProvider = optionsProvider;
        _mayPrompt = mayPrompt ?? (() => true);
        _connectToPipe = connectToPipe ?? ConnectNamedPipeAsync;
    }

    private readonly Func<string, CancellationToken, Task<Stream>> _connectToPipe;

    private readonly TimeSpan _answerTimeout;

    /// <summary>How long the helper may take to send its Hello once the pipe is connected (test seam).</summary>
    private readonly TimeSpan _helloTimeout;

    public event EventHandler<CameraLogEntry>? LogEmitted;

    // ---- ICameraService -----------------------------------------------------------------------------------------

    public async Task<CameraStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await CallAsync<CameraStatus>(BrokerMethods.GetStatus, null, cancellationToken, shortCall: true).ConfigureAwait(false);
        }
        catch (BrokerUnavailableException ex)
        {
            return CameraStatus.Disconnected(ex.Message);
        }
    }

    public async Task<CameraSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await CallAsync<CameraSettings>(BrokerMethods.GetSettings, null, cancellationToken, shortCall: true).ConfigureAwait(false);
        }
        catch (BrokerUnavailableException ex)
        {
            // No failure result to map to: surface it as the transport failure the in-process service would throw.
            throw new PentaxTransportException(ex.Message, ex);
        }
    }

    public async Task<CaptureResult> CaptureAsync(CaptureRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return await CallLongAsync<CaptureResult>(BrokerMethods.Capture, BrokerProtocol.ToPayload(request), cancellationToken).ConfigureAwait(false);
        }
        catch (BrokerUnavailableException ex)
        {
            return new CaptureResult { Success = false, ErrorMessage = ex.Message };
        }
    }

    /// <summary>Synchronous by contract (the UI's "Close shutter now"): waits briefly for the broker's answer.</summary>
    public bool EndBulbExposureEarly()
    {
        if (_pipe is null)
        {
            return false;
        }

        try
        {
            // Review 20 Nov 2026: the wait itself is bounded too. The token only sends a Cancel frame; a hung helper never
            // answers it, and this call runs on the UI thread in the middle of a Bulb exposure.
            using var timeout = new CancellationTokenSource(EndBulbTimeout);
            return Task.Run(() => CallAsync<bool>(
                    BrokerMethods.EndBulbExposureEarly, null, timeout.Token, allowLaunch: false, maxWait: EndBulbTimeout + EndBulbTimeout))
                .GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or BrokerUnavailableException or PentaxTransportException or InvalidOperationException)
        {
            return false;
        }
    }

    public async Task<CameraSettingsResult> ApplySettingsAsync(CameraSettingsUpdate update, CancellationToken cancellationToken = default)
    {
        try
        {
            return await CallAsync<CameraSettingsResult>(BrokerMethods.ApplySettings, BrokerProtocol.ToPayload(update), cancellationToken, shortCall: true).ConfigureAwait(false);
        }
        catch (BrokerUnavailableException ex)
        {
            return new CameraSettingsResult { Success = false, ErrorMessage = ex.Message };
        }
    }

    public Task<bool> SetDriveModeAsync(DriveMode mode, CancellationToken cancellationToken = default) => CallBoolAsync(BrokerMethods.SetDriveMode, mode, cancellationToken);

    public Task<bool> SetFlashModeAsync(FlashMode mode, CancellationToken cancellationToken = default) => CallBoolAsync(BrokerMethods.SetFlashMode, mode, cancellationToken);

    public Task<bool> SetWhiteBalanceAsync(WhiteBalanceMode mode, CancellationToken cancellationToken = default) => CallBoolAsync(BrokerMethods.SetWhiteBalance, mode, cancellationToken);

    public Task<bool> SetAutoFocusModeAsync(AutoFocusMode mode, CancellationToken cancellationToken = default) => CallBoolAsync(BrokerMethods.SetAutoFocusMode, mode, cancellationToken);

    public Task<bool> SetAeMeteringAsync(AeMetering mode, CancellationToken cancellationToken = default) => CallBoolAsync(BrokerMethods.SetAeMetering, mode, cancellationToken);

    public Task<bool> SetColorSpaceAsync(ColorSpace colorSpace, CancellationToken cancellationToken = default) => CallBoolAsync(BrokerMethods.SetColorSpace, colorSpace, cancellationToken);

    public Task<bool> SetAfPointSelectAsync(AutoFocusPointSelect mode, CancellationToken cancellationToken = default) => CallBoolAsync(BrokerMethods.SetAfPointSelect, mode, cancellationToken);

    public Task<bool> SetAfPointAsync(AfPoint point, CancellationToken cancellationToken = default) => CallBoolAsync(BrokerMethods.SetAfPoint, point, cancellationToken);

    public Task<bool> PressGreenButtonAsync(CancellationToken cancellationToken = default) => CallBoolAsync<object?>(BrokerMethods.PressGreenButton, null, cancellationToken);

    public Task<bool> TriggerAutoFocusAsync(CancellationToken cancellationToken = default) => CallBoolAsync<object?>(BrokerMethods.TriggerAutoFocus, null, cancellationToken);

    public Task<bool> SetAeLockAsync(bool locked, CancellationToken cancellationToken = default) => CallBoolAsync(BrokerMethods.SetAeLock, locked, cancellationToken);

    public Task<bool> PressDustRemovalAsync(CancellationToken cancellationToken = default) => CallBoolAsync<object?>(BrokerMethods.PressDustRemoval, null, cancellationToken);

    public async Task<ImportResult> ImportPendingFramesAsync(ImportRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return await CallLongAsync<ImportResult>(BrokerMethods.ImportPendingFrames, BrokerProtocol.ToPayload(request), cancellationToken).ConfigureAwait(false);
        }
        catch (BrokerUnavailableException ex)
        {
            return new ImportResult { Success = false, ErrorMessage = ex.Message };
        }
    }

    // ---- Plumbing -------------------------------------------------------------------------------------------------

    private async Task<bool> CallBoolAsync<TArg>(string method, TArg argument, CancellationToken cancellationToken)
    {
        try
        {
            JsonElement? payload = argument is null ? null : BrokerProtocol.ToPayload(argument);
            return await CallAsync<bool>(method, payload, cancellationToken, shortCall: true).ConfigureAwait(false);
        }
        catch (BrokerUnavailableException ex)
        {
            // The in-process service returns false (and logs) when a setting could not be sent.
            Emit(CameraLogLevel.Error, $"Pentax.Pslr: {method}: {ex.Message}");
            return false;
        }
    }

    /// <summary>A capture or an import: no answer bound (a Bulb exposure or a big download takes as long as it takes), and short calls
    /// made meanwhile are not bounded either (<see cref="DefaultAnswerTimeout"/>).</summary>
    private async Task<T> CallLongAsync<T>(string method, JsonElement? payload, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _longCalls);
        try
        {
            return await CallAsync<T>(method, payload, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _longCalls);
        }
    }

    /// <param name="maxWait">When set, the wait for the answer gives up after this long with <see cref="TimeoutException"/>
    /// (the request stays cancelled on the broker side). Without it the call waits for the broker's own answer.</param>
    /// <param name="shortCall">Audit K7: a short call with no <paramref name="maxWait"/> still gets the safety bound, unless a capture or
    /// an import is running; a bound that runs out cancels the request and fails as <see cref="BrokerUnavailableException"/>
    /// (<see cref="HelperNotAnsweringMessage"/>) - the callers already map that to a failed result.</param>
    private async Task<T> CallAsync<T>(
        string method, JsonElement? payload, CancellationToken cancellationToken, bool allowLaunch = true, TimeSpan? maxWait = null, bool shortCall = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        var pipe = allowLaunch ? await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false) : _pipe
            ?? throw new BrokerUnavailableException(BrokerLostMessage);

        var id = Interlocked.Increment(ref _nextId);
        var completion = new TaskCompletionSource<BrokerMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;
        try
        {
            var request = new BrokerMessage
            {
                Kind = BrokerMessageKind.Request,
                Id = id,
                Method = method,
                Payload = payload,
                Options = SnapshotOptions()
            };

            try
            {
                await BrokerProtocol.WriteAsync(pipe, request, _writeLock, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                DropConnection(pipe);
                throw new BrokerUnavailableException(BrokerLostMessage);
            }

            BrokerMessage response;
            using (cancellationToken.Register(() => _ = SendCancelAsync(pipe, id)))
            {
                var safetyBound = maxWait is null && shortCall && Volatile.Read(ref _longCalls) == 0 ? _answerTimeout : (TimeSpan?)null;
                try
                {
                    response = maxWait is { } bound
                        ? await completion.Task.WaitAsync(bound).ConfigureAwait(false)
                        : safetyBound is { } ceiling
                            ? await completion.Task.WaitAsync(ceiling).ConfigureAwait(false)
                            : await completion.Task.ConfigureAwait(false);
                }
                catch (TimeoutException) when (maxWait is null && safetyBound is not null)
                {
                    _ = SendCancelAsync(pipe, id);
                    Emit(CameraLogLevel.Error, $"Pentax.Pslr: {method}: no answer from the camera helper in {safetyBound.Value.TotalSeconds:0} s");
                    throw new BrokerUnavailableException(HelperNotAnsweringMessage);
                }
            }

            if (response.Ok)
            {
                return BrokerProtocol.FromPayload<T>(response.Payload);
            }

            var message = response.Error ?? "Camera broker error.";
            throw response.ErrorKind switch
            {
                // Cancelled by this caller: the usual cancellation. Cancelled on the broker side for another reason
                // (the broker shutting down, the service's own timeout): an ordinary failure, as in-process.
                BrokerErrorKind.Cancelled when cancellationToken.IsCancellationRequested => new OperationCanceledException(message, cancellationToken),
                BrokerErrorKind.Cancelled => new BrokerUnavailableException("Cancelled or timed out."),
                BrokerErrorKind.Transport => new PentaxTransportException(message),
                BrokerErrorKind.Protocol => new PentaxProtocolException(message),
                BrokerErrorKind.InvalidArgument => new ArgumentException(message),
                _ => new InvalidOperationException(message)
            };
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    private CameraConnectionOptions SnapshotOptions()
    {
        var current = _optionsProvider.GetCurrent();
        return new CameraConnectionOptions { TimeoutSeconds = current.TimeoutSeconds, OutputDirectory = current.OutputDirectory };
    }

    private async Task<Stream> EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_pipe is { } existing)
        {
            return existing;
        }

        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_pipe is { } connected)
            {
                return connected;
            }

            if (_declined && !_mayPrompt())
            {
                throw new BrokerUnavailableException(ElevationDeclinedMessage);
            }

            var pipeName = $"PentaxK200D.CameraBroker.{Environment.ProcessId}.{Guid.NewGuid():N}";
            if (!await _launchBroker(pipeName, cancellationToken).ConfigureAwait(false))
            {
                _declined = true;
                throw new BrokerUnavailableException(ElevationDeclinedMessage);
            }

            _declined = false;
            Stream pipe;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(ConnectTimeout);
                pipe = await _connectToPipe(pipeName, timeout.Token).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                // Release audit 27.11.2026 B1: the pipe's ACL does not admit this user - a photographer-facing failure.
                throw new BrokerUnavailableException(ConnectionRefusedMessage);
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                throw new BrokerUnavailableException($"The camera helper process did not answer ({ex.Message}).");
            }

            // Review 20 Nov 2026: the Hello read is bounded too (it runs under _connectLock, so a helper that connects but
            // never speaks used to freeze every later camera call), and a failed read closes the pipe instead of leaking it.
            BrokerMessage? hello;
            try
            {
                using var helloTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                helloTimeout.CancelAfter(_helloTimeout);
                hello = await BrokerProtocol.ReadAsync(pipe, helloTimeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or OperationCanceledException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                throw new BrokerUnavailableException($"The camera helper process did not answer ({ex.Message}).");
            }

            if (hello is not { Kind: BrokerMessageKind.Hello } || !IsSupportedVersion(hello))
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                throw new BrokerUnavailableException("The camera helper process is from another version of the app.");
            }

            // Review 20 Nov 2026: the previous reader (its pipe already dropped) no longer needs its token source.
            _readerCancellation?.Dispose();
            var readerCancellation = new CancellationTokenSource();
            _readerCancellation = readerCancellation;
            _pipe = pipe;
            _ = ReadLoopAsync(pipe, readerCancellation.Token);
            return pipe;
        }
        finally
        {
            _connectLock.Release();
        }
    }

    /// <summary>A Hello whose payload is not a version number is another app's helper, not a crash.</summary>
    private static bool IsSupportedVersion(BrokerMessage hello)
    {
        try
        {
            return BrokerProtocol.FromPayload<int>(hello.Payload) == BrokerProtocol.Version;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            return false;
        }
    }

    private static async Task<Stream> ConnectNamedPipeAsync(string pipeName, CancellationToken cancellationToken)
    {
        // Impersonation level: the helper checks output folders by writing a probe file as this user (RunAsClient).
        var pipe = new NamedPipeClientStream(
            ".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Impersonation);
        try
        {
            await pipe.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task ReadLoopAsync(Stream pipe, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var message = await BrokerProtocol.ReadAsync(pipe, cancellationToken).ConfigureAwait(false);
                if (message is null)
                {
                    break;
                }

                switch (message.Kind)
                {
                    case BrokerMessageKind.Response when _pending.TryGetValue(message.Id, out var completion):
                        completion.TrySetResult(message);
                        break;
                    case BrokerMessageKind.Log when message.Payload is not null:
                        RaiseLog(BrokerProtocol.FromPayload<CameraLogEntry>(message.Payload));
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            // Pipe broken or closing - handled below. Review 20 Nov 2026: any exception, not a listed few - the loop used to
            // end on an unlisted one without dropping the connection, and every later call then waited forever.
            System.Diagnostics.Debug.WriteLine($"CameraBrokerClient: reader stopped: {ex.GetType().Name}: {ex.Message}");
        }

        DropConnection(pipe);
    }

    /// <summary>A log subscriber's own failure must not end the pipe's reader.</summary>
    private void RaiseLog(CameraLogEntry entry)
    {
        try
        {
            LogEmitted?.Invoke(this, entry);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"CameraBrokerClient: log subscriber failed: {ex.Message}");
        }
    }

    private void DropConnection(Stream pipe)
    {
        if (!ReferenceEquals(Interlocked.CompareExchange(ref _pipe, null, pipe), pipe))
        {
            return;
        }

        _readerCancellation?.Cancel();
        pipe.Dispose();
        foreach (var completion in _pending.Values)
        {
            completion.TrySetException(new BrokerUnavailableException(BrokerLostMessage));
        }
    }

    private async Task SendCancelAsync(Stream pipe, long id)
    {
        try
        {
            await BrokerProtocol.WriteAsync(pipe, new BrokerMessage { Kind = BrokerMessageKind.Cancel, Id = id }, _writeLock, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The broker has gone; the pending call fails with BrokerLostMessage.
        }
    }

    private void Emit(CameraLogLevel level, string message) =>
        LogEmitted?.Invoke(this, new CameraLogEntry(DateTimeOffset.Now, level, message));

    /// <summary>Closing the pipe ends the broker: it cancels what is still running there (the camera service closes its
    /// connection in finally) and exits.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_pipe is { } pipe)
        {
            DropConnection(pipe);
        }

        _readerCancellation?.Dispose();
    }

    /// <summary>The broker itself is not available (not started, gone). Mapped to the service's ordinary failure
    /// results by the public members; never escapes for calls that have such a result.</summary>
    private sealed class BrokerUnavailableException(string message) : Exception(message);
}
