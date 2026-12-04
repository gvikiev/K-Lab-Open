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

/// <summary>CaptureAsync and what it needs: the timing and buffer constants, the wait for the new buffer, the file writing, the log of a refused press.</summary>
public sealed partial class PentaxPslrCameraService
{
    // Resolution argument for [02 01] Select Buffer - PslrResolution.Max in pslr.c's own naming; there is no
    // lower-resolution preview buffer this app ever asks for, so it's a named constant rather than a magic
    // number repeated at the one call site.
    private const int MaxResolution = 10;

    /// <summary>The resolution number a JPEG download asks for. Diagnostics menu 20 on a real body (2 Dec 2026): the number is the index of the
    /// camera's own size table - 1 gave 3008x2000 (6M), 2 gave 1824x1216 (2M), and 3 up to 10 all gave the full 3872x2592 - so the size set on the
    /// camera (status 0x7C: 0 = 10M, 1 = 6M, 2 = 2M) is what the download must ask for; before, it always asked 10 and the setting changed nothing.
    /// Index 0 (10M) was checked as well (second Diagnostics run, 2 Dec 2026): 0 gives 3872x2592. An unknown size asks 10 (also the full frame). The buffer type and the quality setting did not change the file (4518 / 4544 /
    /// 4541 KB for 3, 2 and 1 star), so the downloaded JPEG is always the camera's best. RAW buffers keep <see cref="MaxResolution"/>.</summary>
    internal static int JpegDownloadResolution(JpegResolution? size) => size switch
    {
        JpegResolution.TenMegapixel => 0,
        JpegResolution.SixMegapixel => 1,
        JpegResolution.TwoMegapixel => 2,
        _ => MaxResolution
    };

    // ⚠ Hardware-unverified: pktriggercord-cli gets an equivalent delay "for free" from the status/settings
    // reads it does between the half- and full-press; this fixed wait is a stand-in until that's replaced by
    // polling an actual "AF locked" status bit (audit P1-6/section 9 - needs a real K200D to verify against).
    private static readonly TimeSpan AutoFocusSettleDelay = TimeSpan.FromMilliseconds(700);

    // Audit 15 Nov 2026 F-01: the operation budget used to be a flat Math.Max(TimeoutSeconds, 15) + 30 s for
    // connect + settings + exposure + download + save, so a Bulb exposure longer than ~40 s (the UI allows up to
    // 3600 s) or a 30 s shutter speed plus a RAW download would be cancelled mid-shot. The budget now adds the
    // exposure itself, plus a download allowance for the bigger RAW transfers.
    // ⚠ Hardware-unverified: the download allowances are estimates from the code's block arithmetic (~260
    // 64 KB blocks for a PEF, each several SCSI exchanges), not measured transfer times.
    private static readonly TimeSpan RawDownloadAllowance = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan JpegCompanionDownloadAllowance = TimeSpan.FromSeconds(15);

    /// <summary>The K200D's slowest timed shutter speed. When a capture doesn't set one (P/Av/Sv modes, where the
    /// body meters its own), the exposure length isn't known up front, so the waits are sized for this worst
    /// case rather than for an instant shot - only the give-up point moves, never the poll cadence.</summary>
    internal static readonly TimeSpan SlowestTimedExposure = TimeSpan.FromSeconds(30);

    // WaitForNewBufferAsync's poll cadence and its original bound (100 polls, ~20 s plus exchange time), which
    // the expected exposure is now added to (F-01).
    private static readonly TimeSpan BufferPollStep = TimeSpan.FromMilliseconds(200);

    // The delay between polls - BufferPollStep, settable only so a test of a shot that never lands does not wait the full ~20 s
    // (same pattern as TransientReconnectDelay). The number of polls is always worked out from BufferPollStep.
    internal static TimeSpan BufferPollInterval { get; set; } = BufferPollStep;

    private const int DefaultBufferPolls = 100;

    // Path.GetInvalidFileNameChars() + LINQ Contains per character used to run on every capture (audit 15 Nov
    // 2026 P-09).
    private static readonly SearchValues<char> InvalidFileNameChars = SearchValues.Create(Path.GetInvalidFileNameChars());

    public async Task<CaptureResult> CaptureAsync(CaptureRequest request, CancellationToken cancellationToken = default)
    {
        if (!TryPlanCapture(request, out var shot, out var invalid))
        {
            return invalid!;
        }

        try
        {
            var captured = await WithCameraAsync(
                (camera, ct) => RunCaptureAsync(camera, shot, ct), "capture", cancellationToken, extraBudget: shot.ExtraBudget).ConfigureAwait(false);

            return captured.Success || !shot.BulbCloseFailed
                ? captured
                : new CaptureResult
                {
                    Success = false,
                    ErrorMessage = WithShutterWarning(shot, captured.ErrorMessage),
                    SettingOutcomes = captured.SettingOutcomes,
                    Status = captured.Status,
                    RawOutput = captured.RawOutput
                };
        }
        catch (Exception ex) when (ex is PentaxTransportException or PentaxProtocolException)
        {
            return new CaptureResult { Success = false, ErrorMessage = WithShutterWarning(shot, ex.Message), RawOutput = string.Empty };
        }
        catch (OperationCanceledException)
        {
            return new CaptureResult { Success = false, ErrorMessage = WithShutterWarning(shot, "Cancelled or timed out."), RawOutput = string.Empty };
        }
    }

    /// <summary>2 Dec 2026: CaptureAsync used to be one method of about 480 lines. It is now <see cref="TryPlanCapture"/> (what is checked before the
    /// camera is touched), <see cref="RunCaptureAsync"/> (the stages below, in order) and one method per stage. The order of the commands and every
    /// message are pinned by CaptureCharacterizationTests.</summary>
    private sealed class CaptureShot(CaptureRequest request)
    {
        public CaptureRequest Request { get; } = request;

        public int IsoValue { get; set; }

        public bool HasShutterSpeed { get; set; }

        public int ShutterNominator { get; set; }

        public int ShutterDenominator { get; set; }

        public bool HasAperture { get; set; }

        public int ApertureNominator { get; set; }

        public int ApertureDenominator { get; set; }

        public CaptureFileFormat FileFormat { get; set; }

        public string Extension { get; set; } = "jpg";

        public bool SaveJpegCompanion { get; set; }

        public string SafePrefix { get; set; } = string.Empty;

        public TimeSpan ExpectedExposure { get; set; }

        public TimeSpan ExtraBudget { get; set; }

        /// <summary>Forum-features audit F3 (28 Nov 2026): set when the Bulb close command failed - every outcome after that says so.</summary>
        public bool BulbCloseFailed { get; set; }
    }

    /// <summary>What one run of the stages learns on the way. A new one per call of the camera lambda.</summary>
    private sealed class CaptureRun(PentaxCamera camera)
    {
        /// <summary>The connection in use; replaced after the one reconnect a transient SCSI condition allows.</summary>
        public PentaxCamera Camera { get; set; } = camera;

        /// <summary>FR v1.0 FR-CAP-03 (21 Nov 2026): stage markers and per-stage durations. Host-side clocks only.</summary>
        public Stopwatch StageClock { get; } = Stopwatch.StartNew();

        public TimeSpan DownloadTime { get; set; }

        public TimeSpan SaveTime { get; set; }

        public CameraStatus StartStatus { get; set; } = null!;

        public List<SettingOutcome> Outcomes { get; } = [];

        public CameraSettingsUpdate SentForReadback { get; set; } = new();

        public uint BufferMaskBefore { get; set; }

        public int BufferNumber { get; set; }

        public TimeSpan ExposureTime { get; set; }

        public byte[] Bytes { get; set; } = [];

        public string? SignatureWarning { get; set; }

        public string FilePath { get; set; } = string.Empty;

        public string? CompanionFilePath { get; set; }

        public string? CompanionWarning { get; set; }
    }

    /// <summary>Validate everything the camera will be asked to accept *before* touching it - an invalid number should read as "bad input", not
    /// "Camera Error", and must never translate into sending 0/0 or some other nonsense value over the wire (audit P1-1). False with the failed
    /// result in <paramref name="invalid"/>.</summary>
    private bool TryPlanCapture(CaptureRequest request, out CaptureShot shot, out CaptureResult? invalid)
    {
        shot = new CaptureShot(request);
        invalid = null;

        int isoValue = 0;
        if (!string.IsNullOrWhiteSpace(request.Iso) &&
            (!int.TryParse(request.Iso, NumberStyles.Integer, CultureInfo.InvariantCulture, out isoValue)
             || isoValue < _profile.IsoMin || isoValue > _profile.IsoMax))
        {
            invalid = Invalid($"Invalid ISO '{request.Iso}' (expected {_profile.IsoMin}-{_profile.IsoMax}).");
            return false;
        }

        shot.IsoValue = isoValue;

        shot.HasShutterSpeed = !string.IsNullOrWhiteSpace(request.ShutterSpeed);
        var shutterNom = 0;
        var shutterDenom = 0;
        if (shot.HasShutterSpeed && !TryParseShutterSpeed(request.ShutterSpeed!, out shutterNom, out shutterDenom))
        {
            invalid = Invalid($"Invalid shutter speed '{request.ShutterSpeed}'.");
            return false;
        }

        (shot.ShutterNominator, shot.ShutterDenominator) = (shutterNom, shutterDenom);

        shot.HasAperture = !string.IsNullOrWhiteSpace(request.Aperture);
        var apertureNom = 0;
        var apertureDenom = 0;
        if (shot.HasAperture && !TryParseAperture(request.Aperture!, out apertureNom, out apertureDenom))
        {
            invalid = Invalid($"Invalid aperture '{request.Aperture}'.");
            return false;
        }

        (shot.ApertureNominator, shot.ApertureDenominator) = (apertureNom, apertureDenom);

        if (string.IsNullOrWhiteSpace(request.OutputDirectory))
        {
            invalid = Invalid("No output directory configured - set one on the Settings page.");
            return false;
        }

        if (request.BulbDuration is { } requestedBulbDuration && requestedBulbDuration <= TimeSpan.Zero)
        {
            invalid = Invalid("Bulb duration must be positive.");
            return false;
        }

        shot.FileFormat = request.FileFormat ?? CaptureFileFormat.Jpeg;
        shot.Extension = shot.FileFormat switch
        {
            CaptureFileFormat.Pef => "pef",
            CaptureFileFormat.Dng => "dng",
            _ => "jpg"
        };
        shot.SaveJpegCompanion = request.SaveJpegCompanion && shot.FileFormat is CaptureFileFormat.Pef or CaptureFileFormat.Dng;
        shot.SafePrefix = SanitizeFileNamePrefix(request.OutputFilePrefix);
        shot.ExpectedExposure = ExpectedExposure(request.BulbDuration, shot.HasShutterSpeed, shutterNom, shutterDenom);
        // Audit 29 Nov 2026 K1: after a Bulb exposure the body spends about as long again on Slow Shutter Speed NR (field run
        // 1 Dec 2026: a 10 s Bulb was ready 20 s after the press) - the host-timed wait and that processing both count.
        shot.ExtraBudget = CaptureExtraBudget(
            request.BulbDuration is null ? shot.ExpectedExposure : shot.ExpectedExposure * 2, shot.FileFormat, shot.SaveJpegCompanion);

        try
        {
            Directory.CreateDirectory(request.OutputDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            invalid = Invalid($"Cannot use output directory '{request.OutputDirectory}': {ex.Message}");
            return false;
        }

        return true;
    }

    /// <summary>The stages of one capture, in the order they run. A stage that cannot go on returns the failed result; the rest only throw what the
    /// transport and the protocol throw (CaptureAsync turns those into a result).</summary>
    private async Task<CaptureResult> RunCaptureAsync(PentaxCamera camera, CaptureShot shot, CancellationToken ct)
    {
        var run = new CaptureRun(camera);
        Stage(CaptureStage.Exposing, "settings, shutter and exposure");

        await ConfigureShotAsync(run, shot, ct).ConfigureAwait(false);
        if (await GuardDialAsync(run, shot, ct).ConfigureAwait(false) is { } dialRefusal)
        {
            return dialRefusal;
        }

        await FocusFirstAsync(run, shot, ct).ConfigureAwait(false);

        // Snapshot the buffer-occupancy mask *before* the press (audit P0-2): if a prior, undownloaded
        // shot is already sitting in the camera (interrupted session, a shot taken from the body's own
        // shutter button), its bit is already set here, and only a newly-set bit after the press can
        // be this shot - taking the mask after the press (the old behaviour) can hand back someone
        // else's image under this capture's file name, then delete it from the camera.
        run.BufferMaskBefore = await run.Camera.GetBufferStatusMaskAsync(ct).ConfigureAwait(false);
        Log(CameraLogLevel.Info, $"Pentax.Pslr: capture: buffer mask before the press 0x{run.BufferMaskBefore:X} ({CountPendingBuffers(run.BufferMaskBefore)} pending).");

        if (shot.Request.BulbDuration is { } duration)
        {
            await PressBulbAsync(run, shot, duration, ct).ConfigureAwait(false);
        }
        else if (await PressAsync(run, shot, ct).ConfigureAwait(false) is { } pressRefusal)
        {
            return pressRefusal;
        }

        if (await FindFrameAsync(run, shot, ct).ConfigureAwait(false) is { } noFrame)
        {
            return noFrame;
        }

        if (await DownloadAndSaveAsync(run, shot, ct).ConfigureAwait(false) is { } notSaved)
        {
            return notSaved;
        }

        await SaveCompanionAsync(run, shot, ct).ConfigureAwait(false);
        return await FinishShotAsync(run, shot, ct).ConfigureAwait(false);
    }

    /// <summary>Capture-process redesign, stage D: read the body first and write only what its dial's mode uses. The app decides the same from its
    /// last status (CaptureOverridesBuilder), but the dial can turn between that refresh and this shot - and the K200D answers S1 = OK to a write it
    /// then ignores (field run 21 Nov 2026, TRACE), so skipping here is the only way the result can say "not sent" instead of pretending.</summary>
    private async Task ConfigureShotAsync(CaptureRun run, CaptureShot shot, CancellationToken ct)
    {
        var request = shot.Request;
        var camera = run.Camera;
        var startStatus = await ReadStatusAsync(camera, ct, withFirmware: false).ConfigureAwait(false);
        run.StartStatus = startStatus;
        // Field run 1 Dec 2026 (23:08): five shutter presses refused with S1=0x82 while the buffer mask was 0x3 - the events
        // log said only "rejected". One line with the body's state at the start of every shot makes such a refusal explainable.
        Log(CameraLogLevel.Info, $"Pentax.Pslr: capture: state at the start - {DescribeShotState(startStatus)}.");
        var rules = ParameterAvailability.For(startStatus);
        run.SentForReadback = new CameraSettingsUpdate
        {
            Iso = WriteIf(!string.IsNullOrWhiteSpace(request.Iso), "ISO", request.Iso, rules.Iso, run.Outcomes),
            ShutterSpeed = WriteIf(shot.HasShutterSpeed, "Shutter", request.ShutterSpeed, rules.ShutterSpeed, run.Outcomes),
            Aperture = WriteIf(shot.HasAperture, "Aperture", request.Aperture, rules.Aperture, run.Outcomes)
        };

        if (run.SentForReadback.Iso is not null)
        {
            // The auto-ISO range goes back as the body holds it - it used to be sent as 0/0, whose effect on the
            // K200D's auto-ISO setting nobody has checked (field check F-4).
            await camera.SetIsoAsync((uint)shot.IsoValue, AutoIsoBound(startStatus.AutoIsoMin), AutoIsoBound(startStatus.AutoIsoMax), ct)
                .ConfigureAwait(false);
        }

        if (run.SentForReadback.ShutterSpeed is not null)
        {
            await camera.SetShutterSpeedAsync(shot.ShutterNominator, shot.ShutterDenominator, ct).ConfigureAwait(false);
        }

        if (run.SentForReadback.Aperture is not null)
        {
            await camera.SetApertureAsync(shot.ApertureNominator, shot.ApertureDenominator, ct).ConfigureAwait(false);
        }

        // Tell the camera what to actually write into the buffer before pressing the shutter - this
        // used to be missing entirely: selecting Pef/Dng in the UI never told the camera to leave
        // JPEG-only mode, so a capture only came out as real RAW if something else (the camera's own
        // menu) had already put it there. RawPlus (not plain Raw) whenever a JPEG companion is also
        // wanted - confirmed on hardware that both representations are reachable from the one buffer
        // slot this produces (see CaptureRequest.SaveJpegCompanion's doc comment).
        var imageFormat = shot.FileFormat switch
        {
            CaptureFileFormat.Pef or CaptureFileFormat.Dng => shot.SaveJpegCompanion ? PslrImageFormat.RawPlus : PslrImageFormat.Raw,
            _ => PslrImageFormat.Jpeg
        };
        await camera.SetImageFormatAsync((uint)imageFormat, ct).ConfigureAwait(false);
        if (shot.FileFormat is CaptureFileFormat.Pef or CaptureFileFormat.Dng)
        {
            var rawFormat = shot.FileFormat == CaptureFileFormat.Dng ? PslrRawFormat.Dng : PslrRawFormat.Pef;
            await camera.SetRawFormatAsync((uint)rawFormat, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The dial must agree with the request before anything is pressed: Bulb only with a Bulb duration and the other way round. Returns
    /// the refusal, or null.</summary>
    private static async Task<CaptureResult?> GuardDialAsync(CaptureRun run, CaptureShot shot, CancellationToken ct)
    {
        if (shot.Request.BulbDuration is not null)
        {
            // A plain full press in Bulb mode without SetBulbAsync(true) first was CONFIRMED on a
            // real K200D (2026-11-14) to wedge the camera badly enough that only pulling the
            // battery recovered it - see PentaxCamera.SetBulbAsync's doc comment. Never press the
            // shutter in Bulb mode outside this branch.
            var preBulbStatus = await run.Camera.GetFullStatusAsync(ct).ConfigureAwait(false);
            if (!ReportsBulbMode(preBulbStatus.ExposureMode))
            {
                return new CaptureResult
                {
                    Success = false,
                    ErrorMessage = $"A Bulb duration was requested, but the camera's exposure-mode dial " +
                                   $"isn't on B right now (reported mode {preBulbStatus.ExposureMode}). " +
                                   "Refusing to press the shutter - turn the dial to B first.",
                    RawOutput = string.Empty
                };
            }

            return null;
        }

        // The mirror image of the check above (review of roadmap A1/A2, S1): a capture that did not
        // ask for Bulb must never fire while the body reports Bulb, or it is exactly the plain full
        // press in Bulb mode confirmed on 2026-11-14 to wedge the camera until the battery is pulled.
        // The app's mode selection follows the body on every status refresh (D14 safeguard), but the
        // dial can be turned between a refresh and this shot - so ask the body itself, here, under
        // the camera lock. Costs one read-only status command per non-Bulb shot; refusing sends
        // nothing further. ⚠ Hardware-unverified: the extra status read before the press.
        var preShotStatus = await run.Camera.GetFullStatusAsync(ct).ConfigureAwait(false);
        return ReportsBulbMode(preShotStatus.ExposureMode) ? DialOnBulbRefusal() : null;
    }

    /// <summary>The half-press that drives the autofocus, for a shot with autofocus before it (never for Bulb).</summary>
    private async Task FocusFirstAsync(CaptureRun run, CaptureShot shot, CancellationToken ct)
    {
        if (shot.Request.BulbDuration is not null || !shot.Request.AutoFocusBeforeShot)
        {
            return;
        }

        // Half-press (argument 1) is what actually drives the AF motor - pslr.c's pslr_focus()
        // vs pslr_shutter() are two distinct commands (ipslr_press_shutter(fullpress=false/true)).
        // A full press alone (what this method used to send unconditionally) never focuses at
        // all, it just fires whatever the lens is currently resting at. The short delay gives the
        // phase-detect AF module time to rack focus before the full press - pktriggercord-cli
        // gets an equivalent delay "for free" from the status/settings reads it does in between.
        // Not attempted for a Bulb shot: autofocus in Bulb mode is unexplored territory and the
        // audit's own Bulb checklist item never covered it - only the exposure sequence itself.
        try
        {
            await run.Camera.PressShutterAsync(fullPress: false, ct).ConfigureAwait(false);
        }
        catch (PentaxProtocolException ex)
        {
            await LogRefusedPressAsync(run.Camera, "half press (autofocus)", ex, run.StartStatus).ConfigureAwait(false);
            if (ex.Code is null)
            {
                throw;
            }

            // The marker lets CameraErrorText say "could not focus" instead of the generic "busy"; the message still starts
            // with "Camera rejected command", which is what CameraFailureClassifier reads.
            throw new PentaxProtocolException($"{ex.Message} {CameraErrorText.AutofocusPressMarker}") { Code = ex.Code };
        }

        await Task.Delay(AutoFocusSettleDelay, ct).ConfigureAwait(false);
    }

    /// <summary>A Bulb shot: open, press, wait host-timed, close - the close always runs, on its own token.</summary>
    private async Task PressBulbAsync(CaptureRun run, CaptureShot shot, TimeSpan duration, CancellationToken ct)
    {
        var camera = run.Camera;

        // Roadmap A1 / 2.2: EndBulbExposureEarly() cuts only the host-timed wait short. The command
        // sequence is exactly a shorter Bulb - SetBulbAsync(false), then the normal buffer wait and
        // download - so an early close keeps the frame instead of stranding it in the camera's buffer.
        // The caller's token still means "abandon the capture" (timeout, shutdown).
        using var earlyEnd = new CancellationTokenSource();
        await camera.SetBulbAsync(true, ct).ConfigureAwait(false);
        try
        {
            // Published inside the try so the finally always clears it (review, S3). An early end that
            // lands before the press still presses, then closes at once: a very short Bulb frame,
            // never a body left in Bulb. ⚠ Hardware-unverified, like the rest of this path.
            Volatile.Write(ref _bulbEarlyEnd, earlyEnd);
            await camera.PressShutterAsync(fullPress: true, ct).ConfigureAwait(false);
            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct, earlyEnd.Token);
            // Review 21 Nov 2026: a pulled cable used to surface only when this wait ended (up to 60 min).
            // The wait now watches the volume's mount state - Windows only, nothing is sent to the camera.
            var presence = _activeConnection?.Transport as IDevicePresence;
            var stillAttached = true;
            try
            {
                stillAttached = await WaitBulbAsync(
                    duration, () => presence?.IsDevicePresent(), BulbPresencePollInterval, waitCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (earlyEnd.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                // Ended early by the user: fall through to the close and the normal download.
            }

            if (!stillAttached)
            {
                // The finally below still tries to close the shutter (best effort, on its own token).
                throw new PentaxTransportException(BulbDeviceLostMessage);
            }
        }
        finally
        {
            Interlocked.CompareExchange(ref _bulbEarlyEnd, null, earlyEnd);
            // Always try to close the shutter, even if the wait was cancelled or something above
            // threw - on its own short-lived token, since by now the caller's own token may
            // already be the reason we're here (audit P0-1's cleanup-token pattern).
            using var bulbCleanupCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await camera.SetBulbAsync(false, bulbCleanupCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is PentaxProtocolException or PentaxTransportException or OperationCanceledException)
            {
                // Best effort - if this fails, the shutter may still be open and need a battery
                // pull to recover (see the confirmed hazard above). There is nothing more
                // software can safely try at this point, but the photographer must be told (audit F3).
                shot.BulbCloseFailed = true;
                Log(CameraLogLevel.Error, $"Pentax.Pslr: capture: {BulbCloseFailedMessage} ({ex.Message})");
            }
        }
    }

    /// <summary>The full press of a shot that is not Bulb. Returns the refusal when the dial turned to B meanwhile, or null.</summary>
    private async Task<CaptureResult?> PressAsync(CaptureRun run, CaptureShot shot, CancellationToken ct)
    {
        // Audit 29 Nov 2026 K2: the autofocus wait above is long enough to turn the dial to B by hand, and the
        // check before it no longer holds. Ask again with nothing but the press after it - one more read-only
        // status command, only for a shot with autofocus. ⚠ Hardware-unverified: a status read right after the
        // half-press and its settle delay.
        if (shot.Request.AutoFocusBeforeShot)
        {
            var pressStatus = await run.Camera.GetFullStatusAsync(ct).ConfigureAwait(false);
            if (ReportsBulbMode(pressStatus.ExposureMode))
            {
                return DialOnBulbRefusal();
            }
        }

        // F-01: a long timed exposure may keep the body busy past the default outcome bound - same
        // command, same poll cadence, later give-up point.
        var pressClock = Stopwatch.StartNew();
        try
        {
            await run.Camera.PressShutterAsync(fullPress: true, shot.ExpectedExposure, ct).ConfigureAwait(false);
        }
        catch (PentaxProtocolException ex)
        {
            await LogRefusedPressAsync(run.Camera, $"full press after {pressClock.Elapsed.TotalSeconds:0.0} s", ex, run.StartStatus, run.BufferMaskBefore)
                .ConfigureAwait(false);
            throw;
        }

        return null;
    }

    /// <summary>Waits for the new buffer bit and sets <see cref="CaptureRun.BufferNumber"/>. Returns the failed result when no frame came, or null.</summary>
    private async Task<CaptureResult?> FindFrameAsync(CaptureRun run, CaptureShot shot, CancellationToken ct)
    {
        var request = shot.Request;

        // Audit 29 Nov 2026 K1: the buffer wait is stretched by the exposure length for a Bulb shot too - its exposure has
        // elapsed (host-timed above), but the camera's noise reduction after it takes about as long (field run 1 Dec 2026:
        // 10 s Bulb ready after 20 s), and the old fixed 20 s could not cover a Bulb of 20 s or more.
        // Audit K8: a shutter speed the dial's mode did not let this app send is not the exposure the camera will take -
        // it meters its own, so wait for the slowest one.
        var shutterWasSent = request.BulbDuration is not null || !shot.HasShutterSpeed || run.SentForReadback.ShutterSpeed is not null;
        var bufferWaitExposure = shutterWasSent ? shot.ExpectedExposure : SlowestTimedExposure;
        int? bufferNumber;
        try
        {
            bufferNumber = await WaitForNewBufferAsync(run.Camera, run.BufferMaskBefore, BufferPollsFor(bufferWaitExposure), ct)
                .ConfigureAwait(false);
        }
        catch (PentaxTransportException ex) when (request.BulbDuration is null && IsTransientCheckCondition(ex))
        {
            // Capture-process redesign, stage D: field run 21 Nov 2026 (TRACE) - ScsiStatus 0x02 while waiting for
            // the buffer of a 3 s exposure; the next connection a second later worked and the frame was in buffer #0.
            // So reconnect once and look for the frame instead of declaring the link lost. Never for Bulb (its own
            // close sequence must not be interrupted by a reconnect). ⚠ Hardware-unverified: seen once.
            Log(CameraLogLevel.Warning, $"Pentax.Pslr: capture: {ex.Message} - reconnecting once to look for the frame.");
            run.Camera = await ReconnectAsync(ct).ConfigureAwait(false);
            var mask = await run.Camera.GetBufferStatusMaskAsync(ct).ConfigureAwait(false);
            var newBits = mask & ~run.BufferMaskBefore;
            if (newBits == 0)
            {
                return new CaptureResult { Success = false, ErrorMessage = CameraErrorText.LinkHiccupNoFrame, RawOutput = string.Empty };
            }

            bufferNumber = BitOperations.TrailingZeroCount(newBits);
            Log(CameraLogLevel.Info, $"Pentax.Pslr: capture: the frame is in buffer #{bufferNumber.Value} after the reconnect - downloading it.");
        }

        if (bufferNumber is null)
        {
            // Capture-process redesign, stage D: the reason comes from the body as it is now - the dial or the AF mode may
            // have been changed by hand during the shot (one of the two causes seen in the field run). The status read at
            // the start is the fallback if this read fails.
            var nowStatus = await TryReadStatusAsync(run.Camera, ct).ConfigureAwait(false) ?? run.StartStatus;
            return new CaptureResult
            {
                Success = false,
                ErrorMessage = CameraErrorText.NoFrame(nowStatus.ModeDial, nowStatus.AutoFocusModeValue, request.AutoFocusBeforeShot),
                SettingOutcomes = run.Outcomes,
                RawOutput = string.Empty
            };
        }

        run.BufferNumber = bufferNumber.Value;
        return null;
    }

    /// <summary>Downloads the master, checks its signature and writes it. A frame that cannot be saved stays in the camera's buffer (audit P0-3).
    /// Returns the failed result, or null.</summary>
    private async Task<CaptureResult?> DownloadAndSaveAsync(CaptureRun run, CaptureShot shot, CancellationToken ct)
    {
        run.ExposureTime = run.StageClock.Elapsed;
        Stage(CaptureStage.Downloading, $"downloading buffer #{run.BufferNumber}");
        var bufferType = ToBufferType(shot.FileFormat);
        run.Bytes = await run.Camera.DownloadBufferAsync(
            run.BufferNumber, bufferType, bufferType == PslrBufferType.JpegMax ? JpegDownloadResolution(run.StartStatus.JpegResolutionValue) : MaxResolution, ct)
            .ConfigureAwait(false);
        run.DownloadTime += run.StageClock.Elapsed - run.ExposureTime;

        if (!ImageSignature.IsValid(shot.FileFormat, run.Bytes, out var signatureWarning))
        {
            // Leave the frame in the camera buffer - do NOT delete it - so a retry/manual recovery is
            // still possible (audit P0-3). Something upstream (a short transfer that slipped past the
            // transport's own length check, a desynced segment chain) produced garbage.
            return new CaptureResult
            {
                Success = false,
                ErrorMessage = $"Downloaded {run.Bytes.Length} bytes failed the {shot.FileFormat} signature check; " +
                               "the frame was left in the camera buffer rather than saved.",
                RawOutput = string.Empty
            };
        }

        run.SignatureWarning = signatureWarning;
        Stage(CaptureStage.Saving, "saving");
        var saveStarted = run.StageClock.Elapsed;
        try
        {
            run.FilePath = await WriteCapturedFileAsync(shot.Request.OutputDirectory, shot.SafePrefix, shot.Extension, run.Bytes, ct, RefuseLinksInOutputPath)
                .ConfigureAwait(false);
            run.SaveTime += run.StageClock.Elapsed - saveStarted;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Could not get the file durably onto disk - again, do not delete the camera's copy.
            return new CaptureResult
            {
                Success = false,
                ErrorMessage = $"Downloaded the image but could not save it to '{shot.Request.OutputDirectory}': {ex.Message}",
                RawOutput = string.Empty
            };
        }

        return null;
    }

    /// <summary>The JPEG companion is a bonus on top of an already-successfully-saved RAW master - a failed/invalid download here must never undo
    /// that or leave the buffer undeleted. Confirmed on hardware that it comes from the very same buffer number, just a different bufferType (audit
    /// section 9 item #13's original "two separate buffers" worry turned out not to apply).</summary>
    private async Task SaveCompanionAsync(CaptureRun run, CaptureShot shot, CancellationToken ct)
    {
        if (!shot.SaveJpegCompanion)
        {
            return;
        }

        try
        {
            // Review 22 Nov 2026: the companion's download is shown as downloading, not under "Saving the frame…".
            Stage(CaptureStage.Downloading, $"downloading the JPEG companion of buffer #{run.BufferNumber}");
            var companionStarted = run.StageClock.Elapsed;
            var jpegBytes = await run.Camera.DownloadBufferAsync(run.BufferNumber, PslrBufferType.JpegMax, JpegDownloadResolution(run.StartStatus.JpegResolutionValue), ct)
                .ConfigureAwait(false);
            run.DownloadTime += run.StageClock.Elapsed - companionStarted;
            if (ImageSignature.IsValid(CaptureFileFormat.Jpeg, jpegBytes, out var jpegSignatureWarning))
            {
                Stage(CaptureStage.Saving, "saving the JPEG companion");
                var companionSaveStarted = run.StageClock.Elapsed;
                run.CompanionFilePath = await WriteCapturedFileAsync(shot.Request.OutputDirectory, shot.SafePrefix, "jpg", jpegBytes, ct, RefuseLinksInOutputPath)
                    .ConfigureAwait(false);
                run.SaveTime += run.StageClock.Elapsed - companionSaveStarted;
                run.CompanionWarning = jpegSignatureWarning;
            }
            else
            {
                run.CompanionWarning = $"JPEG companion ({jpegBytes.Length} bytes) failed its signature check - not saved.";
            }
        }
        catch (Exception ex) when (ex is PentaxProtocolException or PentaxTransportException or IOException
                                       or UnauthorizedAccessException or OperationCanceledException)
        {
            // Review 20 Nov 2026: a cancellation here too - the RAW master is already saved.
            run.CompanionWarning = ex is OperationCanceledException
                ? "JPEG companion download was cancelled or timed out - not saved."
                : $"JPEG companion download/save failed: {ex.Message}";
        }
    }

    /// <summary>Only acknowledge/delete the camera-side buffer after the file is durably on disk and has passed the signature check. Then read the
    /// post-shot status in this same session (audit P1-3). Review 20 Nov 2026: from here on the frame is saved - a failure is a warning, never a
    /// failed capture.</summary>
    private async Task<CaptureResult> FinishShotAsync(CaptureRun run, CaptureShot shot, CancellationToken ct)
    {
        var (postShotStatus, afterSaveWarning) = await FinishAfterSaveAsync(
            token => run.Camera.DeleteBufferAsync(run.BufferNumber, token),
            token => ReadStatusAsync(run.Camera, token),
            ct).ConfigureAwait(false);
        if (afterSaveWarning is not null)
        {
            _closeConnectionAfterOperation = true;
        }

        var warnings = new[] { run.SignatureWarning, run.CompanionWarning, afterSaveWarning }.Where(w => w is not null);
        var timings = new CaptureTimings(run.ExposureTime, run.DownloadTime, run.SaveTime);
        Log(CameraLogLevel.Info, $"Capture timings: {timings.Describe()}.");

        return new CaptureResult
        {
            Success = true,
            FilePath = run.FilePath,
            CompanionFilePath = run.CompanionFilePath,
            Timings = timings,
            Status = postShotStatus,
            AfterSaveWarning = shot.BulbCloseFailed
                ? string.Join(" ", new[] { BulbCloseUnconfirmedWarning, afterSaveWarning }.Where(w => w is not null))
                : afterSaveWarning,
            SettingOutcomes = postShotStatus is null
                ? run.Outcomes
                : [.. run.Outcomes, .. SettingsReadback.Outcomes(run.SentForReadback, postShotStatus)],
            RawOutput = $"Downloaded {run.Bytes.Length} bytes from buffer #{run.BufferNumber}." +
                        string.Concat(warnings.Select(w => $" Warning: {w}"))
        };
    }

    private static CaptureResult Invalid(string message) => new() { Success = false, ErrorMessage = message, RawOutput = string.Empty };

    private static CaptureResult DialOnBulbRefusal() => Invalid(
        "The camera's exposure-mode dial is on B (Bulb), but no Bulb duration was requested. Refusing to press the " +
        "shutter - set the exposure mode to Bulb in the app and enter a Bulb time, or turn the dial off B.");

    // Appended, never prepended: CameraFailureClassifier reads a lost link from the start of the message.
    private static string? WithShutterWarning(CaptureShot shot, string? message) => shot.BulbCloseFailed ? $"{message} {BulbCloseFailedMessage}" : message;

    private static async Task<int?> WaitForNewBufferAsync(PentaxCamera camera, uint maskBefore, int maxPolls, CancellationToken cancellationToken)
    {
        for (var i = 0; i < maxPolls; i++)
        {
            var mask = await camera.GetBufferStatusMaskAsync(cancellationToken).ConfigureAwait(false);
            var newlySet = mask & ~maskBefore;
            if (newlySet != 0)
            {
                return System.Numerics.BitOperations.TrailingZeroCount(newlySet);
            }

            await Task.Delay(BufferPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>How long the capture's exposure itself is expected to take: the Bulb duration when there is one,
    /// the requested timed shutter speed when there is one, otherwise <see cref="SlowestTimedExposure"/> (the
    /// body meters its own shutter speed and it isn't known here).</summary>
    internal static TimeSpan ExpectedExposure(TimeSpan? bulbDuration, bool hasShutterSpeed, int shutterNominator, int shutterDenominator)
    {
        if (bulbDuration is { } bulb)
        {
            return bulb;
        }

        if (hasShutterSpeed && shutterNominator > 0 && shutterDenominator > 0)
        {
            return TimeSpan.FromSeconds((double)shutterNominator / shutterDenominator);
        }

        return SlowestTimedExposure;
    }

    /// <summary>F-01's addition to <see cref="OperationBudget"/> for a capture.</summary>
    internal static TimeSpan CaptureExtraBudget(TimeSpan expectedExposure, CaptureFileFormat fileFormat, bool saveJpegCompanion)
    {
        var extra = expectedExposure > TimeSpan.Zero ? expectedExposure : TimeSpan.Zero;
        if (fileFormat is CaptureFileFormat.Pef or CaptureFileFormat.Dng)
        {
            extra += RawDownloadAllowance;
        }

        if (saveJpegCompanion)
        {
            extra += JpegCompanionDownloadAllowance;
        }

        return extra;
    }

    /// <summary>The original 100-poll bound of <see cref="WaitForNewBufferAsync"/> plus enough 200 ms polls to
    /// cover <paramref name="expectedExposure"/> (F-01) - the buffer only fills once the exposure ends.</summary>
    internal static int BufferPollsFor(TimeSpan expectedExposure) =>
        expectedExposure <= TimeSpan.Zero
            ? DefaultBufferPolls
            : checked(DefaultBufferPolls + (int)Math.Ceiling(expectedExposure.TotalMilliseconds / BufferPollStep.TotalMilliseconds));

    /// <summary>Writes <paramref name="bytes"/> durably to a unique path under <paramref name="directory"/>,
    /// never silently overwriting an existing file (audit P1-6): the same-second timestamp prefix the
    /// caller builds the file name from isn't unique enough to rule out a collision, and the caller only
    /// deletes the camera's copy of the image after this returns successfully - a silent overwrite here would
    /// destroy a previous, still-undeleted-from-camera file. Writes through a ".part" temp file plus
    /// <see cref="File.Move(string, string)"/> so a crash/power loss mid-write can never leave a truncated
    /// file at the final path.</summary>
    /// <param name="refuseLinks">Review 20 Nov 2026 (elevated helper only): the folder passed the broker's link check
    /// before the exposure, but a link could be swapped in during it (minutes for Bulb); the path is checked again right
    /// before the file is created, so the elevated write never follows a junction or symbolic link.</param>
    /// <summary>
    /// Review 20 Nov 2026: the steps after the frame is durably on disk - clear the camera's copy, read the post-shot
    /// status. A failure or cancellation here used to turn a saved frame into a failed capture (the file on disk, the app
    /// showing an error, the camera copy left for Import to duplicate); it is now a warning on a successful capture.
    /// </summary>
    internal static async Task<(CameraStatus? Status, string? Warning)> FinishAfterSaveAsync(
        Func<CancellationToken, Task> deleteBuffer, Func<CancellationToken, Task<CameraStatus>> readStatus, CancellationToken ct)
    {
        try
        {
            await deleteBuffer(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PentaxProtocolException or PentaxTransportException or OperationCanceledException)
        {
            return (null, $"The frame was saved, but the camera's copy could not be cleared ({Describe(ex)}); it may come back on Import.");
        }

        try
        {
            return (await readStatus(ct).ConfigureAwait(false), null);
        }
        catch (Exception ex) when (ex is PentaxProtocolException or PentaxTransportException or OperationCanceledException)
        {
            return (null, $"The frame was saved; the camera status after the shot could not be read ({Describe(ex)}).");
        }

        static string Describe(Exception ex) => ex is OperationCanceledException ? "cancelled or timed out" : ex.Message;
    }

    internal static async Task<string> WriteCapturedFileAsync(
        string directory, string prefix, string extension, byte[] bytes, CancellationToken cancellationToken, bool refuseLinks = false)
    {
        if (refuseLinks && Broker.BrokerOutputPolicy.FindReparsePoint(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory))) is { } link)
        {
            throw new IOException($"the folder path now goes through a link or junction ('{link}'), which the camera helper does not follow");
        }

        for (var suffix = 0; suffix < 1000; suffix++)
        {
            var fileName = suffix == 0 ? $"{prefix}.{extension}" : $"{prefix}_{suffix}.{extension}";
            var filePath = Path.Combine(directory, fileName);
            if (File.Exists(filePath))
            {
                continue;
            }

            // Review 20 Nov 2026: only a real name race moves on to the next suffix - another writer's ".part" (left alone,
            // it is not ours) or a file that appeared under the final name. A write error (disk full) used to look like a
            // race and re-wrote the whole image up to 1000 times; a cancelled write used to leave its ".part" behind.
            var tempPath = filePath + ".part";
            FileStream stream;
            try
            {
                stream = new FileStream(
                    tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    bufferSize: 81920, FileOptions.Asynchronous | FileOptions.WriteThrough);
            }
            catch (IOException) when (File.Exists(tempPath))
            {
                continue;
            }

            try
            {
                await using (stream)
                {
                    await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }

            try
            {
                File.Move(tempPath, filePath, overwrite: false);
                return filePath;
            }
            catch (IOException) when (File.Exists(filePath))
            {
                TryDeleteFile(tempPath); // someone took the name meanwhile: ours goes, the next suffix is tried
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }
        }

        throw new IOException($"Could not find an unused file name for '{prefix}.{extension}' in '{directory}'.");
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: a stray ".part" is never shown as a frame.
        }
    }

    /// <summary>Strips path separators, ".." traversal, and any character Windows rejects in a file name from
    /// a caller-supplied prefix, falling back to a fixed name if nothing usable survives (audit P1-6). This
    /// app's own callers only ever build this from a fixed string plus a timestamp, but <see cref="CaptureRequest.OutputFilePrefix"/>
    /// is a public, freely-settable property of the <see cref="ICameraService"/> contract.</summary>
    internal static string SanitizeFileNamePrefix(string prefix)
    {
        var cleaned = StripInvalidFileNameChars(prefix)
            .Replace("..", string.Empty)
            .Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "capture" : cleaned;
    }

    private static string StripInvalidFileNameChars(string value)
    {
        if (value.AsSpan().IndexOfAny(InvalidFileNameChars) < 0)
        {
            return value;
        }

        var builder = new System.Text.StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (!InvalidFileNameChars.Contains(c))
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    /// <summary>One line of the body's state for the events log: the buffer mask first (a refused press at 23:08 on 1 Dec 2026 went with
    /// mask 0x3), then what else decides whether a press is accepted. Numbers and fixed names only - no serial, no EXIF.</summary>
    internal static string DescribeShotState(CameraStatus s)
    {
        var mask = s.RawFields is { } f && f.TryGetValue("buffer mask", out var m) ? m : "?";
        return $"buffer mask {mask} ({s.PendingBuffers?.ToString(CultureInfo.InvariantCulture) ?? "?"} pending), dial {s.ModeDial}, "
               + $"AF mode {s.AutoFocusModeValue?.ToString() ?? "MF"}, drive {s.DriveModeValue?.ToString() ?? "?"}, "
               + $"focused AF point {s.FocusedAfPointValue?.ToString() ?? "none"}, flash {s.FlashModeValue?.ToString() ?? "?"}, "
               + $"lens aperture range {(s.LensReportsApertureRange is { } l ? (l ? "reported" : "not reported") : "?")}, "
               + $"battery raw {s.BatteryRestRaw?.ToString(CultureInfo.InvariantCulture) ?? "?"}/{s.BatteryLoadRaw?.ToString(CultureInfo.InvariantCulture) ?? "?"}";
    }

    /// <summary>The camera refused a shutter press (S1 0x81/0x82/0x83): one status read straight after, on its own short token, and one
    /// events-log line comparing it with the start of the shot. The full status dump itself lands in the protocol trace. Never throws
    /// for a failed read - the original refusal is the error the photographer gets. ⚠ Hardware-unverified: that the body answers a
    /// status read right after the refusal (the trace of 1 Dec 2026 shows the app's next command, Connect 0, answered).</summary>
    private async Task LogRefusedPressAsync(PentaxCamera camera, string what, PentaxProtocolException refusal, CameraStatus startStatus, uint? maskBefore = null)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var now = await TryReadStatusAsync(camera, cts.Token).ConfigureAwait(false);
            var before = maskBefore is { } b ? $"buffer mask before the press 0x{b:X}; " : string.Empty;
            Log(CameraLogLevel.Warning,
                $"Pentax.Pslr: capture: the camera refused the {what} ({refusal.Message}). {before}at the start - {DescribeShotState(startStatus)}; "
                + $"now - {(now is null ? "status read failed" : DescribeShotState(now))}.");
        }
        catch (Exception ex) when (ex is OperationCanceledException or PentaxTransportException or PentaxProtocolException)
        {
            Log(CameraLogLevel.Warning, $"Pentax.Pslr: capture: the camera refused the {what} ({refusal.Message}); no status could be read after it.");
        }
    }
}
