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

/// <summary>Status reads: GetStatusAsync, the firmware version, the pending-buffer count.</summary>
public sealed partial class PentaxPslrCameraService
{
    public async Task<CameraStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await WithCameraAsync(async (camera, ct) =>
            {
                return await ReadStatusAsync(camera, ct).ConfigureAwait(false);
            }, "get status", cancellationToken, logProgress: false).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PentaxTransportException or PentaxProtocolException)
        {
            return CameraStatus.Disconnected(ex.Message);
        }
        catch (OperationCanceledException)
        {
            return CameraStatus.Disconnected("Cancelled or timed out.");
        }
    }

    public Task<CameraSettings> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        // The K200D's status dump already carries every setting we expose (drive mode, AF mode, etc.) -
        // there's no separate "settings" read in the protocol. Nothing here is exercised by the UI today
        // (CaptureViewModel reads everything off CameraStatus instead).
        Task.FromResult(new CameraSettings
        {
            RawText = "Not implemented for the native backend: all settings are already on CameraStatus."
        });

    private async Task<string?> GetFirmwareVersionCachedAsync(PentaxCamera camera, CancellationToken cancellationToken)
    {
        if (_cachedFirmwareVersion is { } cached)
        {
            return cached;
        }

        var firmware = await camera.GetFirmwareVersionAsync(cancellationToken).ConfigureAwait(false);
        _cachedFirmwareVersion = firmware;
        return firmware;
    }

    /// <summary>
    /// Frames still waiting in the camera's buffer: one per set bit of the status dump's buffer mask (RAW+JPEG
    /// shares one slot, so one bit per shot). Roadmap A4 / 4.1.
    /// ⚠ Hardware-unverified: that the status buffer's mask matches GetBufferStatusMaskAsync (hardware test
    /// I-05).
    /// </summary>
    internal static int CountPendingBuffers(uint bufferMask) => BitOperations.PopCount(bufferMask);

    /// <summary>One full-status read turned into a <see cref="CameraStatus"/>, with the raw dump's battery bytes (stage 3a)
    /// and, when asked, the cached firmware version. The battery reading also goes to the protocol trace, one line per
    /// status, so a calibration can be done from ordinary sessions' logs.</summary>
    private async Task<CameraStatus> ReadStatusAsync(PentaxCamera camera, CancellationToken cancellationToken, bool withFirmware = true)
    {
        var raw = await camera.GetFullStatusRawAsync(cancellationToken).ConfigureAwait(false);
        var firmware = withFirmware ? await GetFirmwareVersionCachedAsync(camera, cancellationToken).ConfigureAwait(false) : null;
        var status = ToCore(_profile.ParseStatus(raw), firmware, raw);
        if (status.BatteryRestRaw is { } rest)
        {
            _tracer.Trace($"# battery raw: rest={rest} load={status.BatteryLoadRaw} (uncalibrated, status 0x168/0x169)");
        }

        return status;
    }

    /// <summary>A status read that may fail without failing the caller (used only to word an error better).</summary>
    private async Task<CameraStatus?> TryReadStatusAsync(PentaxCamera camera, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadStatusAsync(camera, cancellationToken, withFirmware: false).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PentaxTransportException or PentaxProtocolException)
        {
            Log(CameraLogLevel.Info, $"Pentax.Pslr: capture: the status read after a missing frame failed ({ex.Message}) - using the one from the start.");
            return null;
        }
    }
}
