using System.Collections.Concurrent;
using System.Text.Json;
using Pentax.Pslr.Protocol;
using Pentax.Pslr.Transport;
using PentaxK200D.Core.Configuration;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Broker;

/// <summary>
/// Audit F-07 / roadmap C2: the broker side of the pipe. Reads requests, calls the real <see cref="ICameraService"/>
/// (in the elevated broker process, the SCSI-capable <c>PentaxPslrCameraService</c>), writes responses, forwards the
/// service's log entries and honours cancel messages. It adds nothing to the camera protocol: the same calls, in the
/// order the app sends them, with the app's own timeout.
/// </summary>
public static class CameraBrokerServer
{
    /// <summary>Serves one client until it closes the pipe or <paramref name="cancellationToken"/> fires.</summary>
    /// <param name="pipe">The connected pipe.</param>
    /// <param name="service">The camera service to forward to.</param>
    /// <param name="applyOptions">Receives the app's connection options carried by each request.</param>
    /// <param name="cancellationToken">Stops serving (broker shutdown); requests in flight are cancelled.</param>
    /// <param name="validateOutputDirectory">Checks the folder of a capture/import before the elevated service writes
    /// to it (18 Nov 2026 audit, section 7); returns the reason it is refused, or null. The broker passes a check that
    /// combines <see cref="BrokerOutputPolicy"/> with a probe write made as the connected user.</param>
    public static async Task RunAsync(
        Stream pipe,
        ICameraService service,
        Action<CameraConnectionOptions> applyOptions,
        CancellationToken cancellationToken,
        Func<string, string?>? validateOutputDirectory = null)
    {
        using var writeLock = new SemaphoreSlim(1, 1);
        using var serving = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var inFlight = new ConcurrentDictionary<long, CancellationTokenSource>();
        var running = new ConcurrentDictionary<long, Task>();

        void OnLog(object? sender, CameraLogEntry entry) =>
            _ = SendQuietlyAsync(pipe, new BrokerMessage { Kind = BrokerMessageKind.Log, Payload = BrokerProtocol.ToPayload(entry) }, writeLock, serving.Token);

        service.LogEmitted += OnLog;
        try
        {
            await BrokerProtocol.WriteAsync(
                pipe,
                new BrokerMessage { Kind = BrokerMessageKind.Hello, Payload = BrokerProtocol.ToPayload(BrokerProtocol.Version) },
                writeLock,
                serving.Token).ConfigureAwait(false);

            while (!serving.IsCancellationRequested)
            {
                BrokerMessage? message;
                try
                {
                    message = await BrokerProtocol.ReadAsync(pipe, serving.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    break;
                }

                if (message is null)
                {
                    break;
                }

                switch (message.Kind)
                {
                    case BrokerMessageKind.Request:
                        var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(serving.Token);
                        inFlight[message.Id] = requestCancellation;
                        var id = message.Id;
                        var task = HandleRequestAsync(
                            pipe, service, applyOptions, validateOutputDirectory, message, requestCancellation, writeLock, inFlight);
                        running[id] = task;

                        // Review 20 Nov 2026: removed only after it was added - a request that finished before the line above
                        // used to remove nothing and then stay in the map for the helper's lifetime.
                        _ = task.ContinueWith(
                            done => running.TryRemove(new KeyValuePair<long, Task>(id, done)),
                            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                        break;
                    case BrokerMessageKind.Cancel when inFlight.TryGetValue(message.Id, out var cancellation):
                        try
                        {
                            cancellation.Cancel();
                        }
                        catch (ObjectDisposedException)
                        {
                        }

                        break;
                }
            }
        }
        finally
        {
            service.LogEmitted -= OnLog;

            // The client is gone (or the broker stops): cancel what is still running and let it finish its own clean-up
            // (the service disconnects the camera in finally) before the caller disposes the service.
            serving.Cancel();
            try
            {
                await Task.WhenAll(running.Values).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Each request already reported its own outcome; nothing is left to tell a client that has gone.
            }
        }
    }

    private static async Task HandleRequestAsync(
        Stream pipe,
        ICameraService service,
        Action<CameraConnectionOptions> applyOptions,
        Func<string, string?>? validateOutputDirectory,
        BrokerMessage request,
        CancellationTokenSource cancellation,
        SemaphoreSlim writeLock,
        ConcurrentDictionary<long, CancellationTokenSource> inFlight)
    {
        await Task.Yield();
        BrokerMessage response;
        try
        {
            if (request.Options is { } options)
            {
                applyOptions(options);
            }

            var payload = await DispatchAsync(service, request, validateOutputDirectory, cancellation.Token).ConfigureAwait(false);
            response = new BrokerMessage { Kind = BrokerMessageKind.Response, Id = request.Id, Ok = true, Payload = payload };
        }
        catch (Exception ex)
        {
            response = new BrokerMessage
            {
                Kind = BrokerMessageKind.Response,
                Id = request.Id,
                Ok = false,
                ErrorKind = ex switch
                {
                    OperationCanceledException => BrokerErrorKind.Cancelled,
                    PentaxTransportException => BrokerErrorKind.Transport,
                    PentaxProtocolException => BrokerErrorKind.Protocol,
                    ArgumentException or InvalidDataException or JsonException => BrokerErrorKind.InvalidArgument,
                    _ => BrokerErrorKind.Other
                },
                Error = BrokerProtocol.Describe(ex)
            };
        }
        finally
        {
            inFlight.TryRemove(request.Id, out _);
            cancellation.Dispose();
        }

        await SendQuietlyAsync(pipe, response, writeLock, CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task<JsonElement?> DispatchAsync(
        ICameraService service, BrokerMessage request, Func<string, string?>? validateOutputDirectory, CancellationToken ct)
    {
        var p = request.Payload;
        return request.Method switch
        {
            BrokerMethods.GetStatus => BrokerProtocol.ToPayload(await service.GetStatusAsync(ct).ConfigureAwait(false)),
            BrokerMethods.GetSettings => BrokerProtocol.ToPayload(await service.GetSettingsAsync(ct).ConfigureAwait(false)),
            BrokerMethods.Capture => BrokerProtocol.ToPayload(await CaptureCheckedAsync(service, BrokerProtocol.FromPayload<CaptureRequest>(p), validateOutputDirectory, ct).ConfigureAwait(false)),
            BrokerMethods.EndBulbExposureEarly => BrokerProtocol.ToPayload(service.EndBulbExposureEarly()),
            BrokerMethods.ApplySettings => BrokerProtocol.ToPayload(await service.ApplySettingsAsync(BrokerProtocol.FromPayload<CameraSettingsUpdate>(p), ct).ConfigureAwait(false)),
            BrokerMethods.SetDriveMode => BrokerProtocol.ToPayload(await service.SetDriveModeAsync(BrokerProtocol.FromPayload<DriveMode>(p), ct).ConfigureAwait(false)),
            BrokerMethods.SetFlashMode => BrokerProtocol.ToPayload(await service.SetFlashModeAsync(BrokerProtocol.FromPayload<FlashMode>(p), ct).ConfigureAwait(false)),
            BrokerMethods.SetWhiteBalance => BrokerProtocol.ToPayload(await service.SetWhiteBalanceAsync(BrokerProtocol.FromPayload<WhiteBalanceMode>(p), ct).ConfigureAwait(false)),
            BrokerMethods.SetAutoFocusMode => BrokerProtocol.ToPayload(await service.SetAutoFocusModeAsync(BrokerProtocol.FromPayload<AutoFocusMode>(p), ct).ConfigureAwait(false)),
            BrokerMethods.SetAeMetering => BrokerProtocol.ToPayload(await service.SetAeMeteringAsync(BrokerProtocol.FromPayload<AeMetering>(p), ct).ConfigureAwait(false)),
            BrokerMethods.SetColorSpace => BrokerProtocol.ToPayload(await service.SetColorSpaceAsync(BrokerProtocol.FromPayload<ColorSpace>(p), ct).ConfigureAwait(false)),
            BrokerMethods.SetAfPointSelect => BrokerProtocol.ToPayload(await service.SetAfPointSelectAsync(BrokerProtocol.FromPayload<AutoFocusPointSelect>(p), ct).ConfigureAwait(false)),
            BrokerMethods.SetAfPoint => BrokerProtocol.ToPayload(await service.SetAfPointAsync(BrokerProtocol.FromPayload<AfPoint>(p), ct).ConfigureAwait(false)),
            BrokerMethods.PressGreenButton => BrokerProtocol.ToPayload(await service.PressGreenButtonAsync(ct).ConfigureAwait(false)),
            BrokerMethods.TriggerAutoFocus => BrokerProtocol.ToPayload(await service.TriggerAutoFocusAsync(ct).ConfigureAwait(false)),
            BrokerMethods.SetAeLock => BrokerProtocol.ToPayload(await service.SetAeLockAsync(BrokerProtocol.FromPayload<bool>(p), ct).ConfigureAwait(false)),
            BrokerMethods.PressDustRemoval => BrokerProtocol.ToPayload(await service.PressDustRemovalAsync(ct).ConfigureAwait(false)),
            BrokerMethods.ImportPendingFrames => BrokerProtocol.ToPayload(await ImportCheckedAsync(service, BrokerProtocol.FromPayload<ImportRequest>(p), validateOutputDirectory, ct).ConfigureAwait(false)),
            _ => throw new ArgumentException($"Unknown broker method '{request.Method}'.")
        };
    }

    /// <summary>A capture only reaches the elevated service when its folder passes the check - otherwise it fails like a
    /// refused capture, before the camera is touched.</summary>
    private static async Task<CaptureResult> CaptureCheckedAsync(
        ICameraService service, CaptureRequest request, Func<string, string?>? validateOutputDirectory, CancellationToken ct)
    {
        if (validateOutputDirectory?.Invoke(request.OutputDirectory) is { } refusal)
        {
            return new CaptureResult { Success = false, ErrorMessage = $"The camera helper refused the output folder: {refusal}" };
        }

        return await service.CaptureAsync(request, ct).ConfigureAwait(false);
    }

    /// <summary>18 Nov 2026 UX audit 4.1: the buffer import writes files too, so it passes the same folder check as a capture.</summary>
    private static async Task<ImportResult> ImportCheckedAsync(
        ICameraService service, ImportRequest request, Func<string, string?>? validateOutputDirectory, CancellationToken ct)
    {
        if (validateOutputDirectory?.Invoke(request.OutputDirectory) is { } refusal)
        {
            return new ImportResult { Success = false, ErrorMessage = $"The camera helper refused the output folder: {refusal}" };
        }

        return await service.ImportPendingFramesAsync(request, ct).ConfigureAwait(false);
    }

    private static async Task SendQuietlyAsync(Stream pipe, BrokerMessage message, SemaphoreSlim writeLock, CancellationToken cancellationToken)
    {
        try
        {
            await BrokerProtocol.WriteAsync(pipe, message, writeLock, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            // The client has gone; the read loop notices and ends the session.
        }
    }
}
