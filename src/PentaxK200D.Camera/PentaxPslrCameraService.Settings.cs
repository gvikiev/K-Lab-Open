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

/// <summary>ApplySettingsAsync, the single settings, the camera's actions (green button, AE lock, dust removal) and the parsing of typed values.</summary>
public sealed partial class PentaxPslrCameraService
{
    public async Task<CameraSettingsResult> ApplySettingsAsync(CameraSettingsUpdate update, CancellationToken cancellationToken = default)
    {
        // Same validate-before-touching-the-camera approach as CaptureAsync (audit P1-1).
        var hasShutterSpeed = !string.IsNullOrWhiteSpace(update.ShutterSpeed);
        var shutterNom = 0;
        var shutterDenom = 0;
        if (hasShutterSpeed && !TryParseShutterSpeed(update.ShutterSpeed!, out shutterNom, out shutterDenom))
        {
            return Invalid($"Invalid shutter speed '{update.ShutterSpeed}'.");
        }

        var hasAperture = !string.IsNullOrWhiteSpace(update.Aperture);
        var apertureNom = 0;
        var apertureDenom = 0;
        if (hasAperture && !TryParseAperture(update.Aperture!, out apertureNom, out apertureDenom))
        {
            return Invalid($"Invalid aperture '{update.Aperture}'.");
        }

        var hasIso = !string.IsNullOrWhiteSpace(update.Iso);
        var isoValue = 0;
        if (hasIso &&
            (!int.TryParse(update.Iso, NumberStyles.Integer, CultureInfo.InvariantCulture, out isoValue)
             || isoValue < _profile.IsoMin || isoValue > _profile.IsoMax))
        {
            return Invalid($"Invalid ISO '{update.Iso}' (expected {_profile.IsoMin}-{_profile.IsoMax}).");
        }

        var hasExposureCompensation = !string.IsNullOrWhiteSpace(update.ExposureCompensation);
        var evNom = 0;
        var evDenom = 0;
        if (hasExposureCompensation && !TryParseExposureCompensation(update.ExposureCompensation!, out evNom, out evDenom))
        {
            return Invalid($"Invalid exposure compensation '{update.ExposureCompensation}'.");
        }

        try
        {
            return await WithCameraAsync(async (camera, ct) =>
            {
                // Capture-process redesign, stage D: read the body first, send only what its dial's mode uses, and say
                // what happened to the rest. The exposure mode is never written: the K200D answers S1 = OK to [18 01] and
                // keeps reporting its mode dial (field run 21 Nov 2026, 7 of 7 writes ignored - TRACE; pkTriggerCord warns
                // "set the mode dial to ... or USER"). It used to go first "so the fields below are accepted" - that never
                // worked on this body. Field check F-2 (dial on P/M) may reopen this for P/Tv/Av/M only.
                var startStatus = await ReadStatusAsync(camera, ct, withFirmware: false).ConfigureAwait(false);
                var rules = ParameterAvailability.For(startStatus);
                var outcomes = new List<SettingOutcome>();

#pragma warning disable CS0618 // read only to say it is not sent
                if (update.ExposureMode is { } exposureMode)
#pragma warning restore CS0618
                {
                    Log(CameraLogLevel.Info, $"Pentax.Pslr: apply settings: exposure mode {exposureMode} not sent - the K200D's mode dial decides.");
                    outcomes.Add(new SettingOutcome("Exposure mode", exposureMode.ToString(),
                        startStatus.ExposureMode ?? ParameterAvailability.DialName(startStatus.ModeDial), SettingOutcomeKind.Skipped,
                        "the K200D does not switch modes over USB - turn the mode dial on the body."));
                }

                if (Allowed(update.JpegImageTone, "Picture tone", rules.ImageTone) is { } jpegImageTone)
                {
                    await camera.SetJpegImageToneAsync(ToProtocolJpegImageTone(jpegImageTone), ct).ConfigureAwait(false);
                }

                // 2 Dec 2026 (Diagnostics menu 17, real body): quality and recorded pixels are written inside [00 09] and read back from the
                // status (0x80, 0x7C). The size reaches the picture through the download (JpegDownloadResolution) - checked on the body: all three
                // sizes came out right in the app (2 Dec 2026). The quality is only the camera's own setting: the downloaded JPEG is always its best.
                if (Allowed(update.JpegQuality, "JPEG quality", rules.JpegQuality) is { } jpegQuality)
                {
                    await camera.SetJpegQualityRawAsync(ToProtocolJpegQuality(jpegQuality), ct).ConfigureAwait(false);
                }

                if (Allowed(update.JpegResolution, "JPEG size", rules.JpegResolution) is { } jpegResolution)
                {
                    await camera.SetJpegResolutionIndexAsync((uint)jpegResolution, ct).ConfigureAwait(false);
                }

                if (WriteIf(hasShutterSpeed, "Shutter", update.ShutterSpeed, rules.ShutterSpeed, outcomes) is not null)
                {
                    await camera.SetShutterSpeedAsync(shutterNom, shutterDenom, ct).ConfigureAwait(false);
                }

                if (WriteIf(hasAperture, "Aperture", update.Aperture, rules.Aperture, outcomes) is not null)
                {
                    await camera.SetApertureAsync(apertureNom, apertureDenom, ct).ConfigureAwait(false);
                }

                if (WriteIf(hasIso, "ISO", update.Iso, rules.Iso, outcomes) is not null)
                {
                    // The auto-ISO range goes back as the body holds it, not as 0/0 (field check F-4).
                    await camera.SetIsoAsync((uint)isoValue, AutoIsoBound(startStatus.AutoIsoMin), AutoIsoBound(startStatus.AutoIsoMax), ct)
                        .ConfigureAwait(false);
                }

                if (WriteIf(hasExposureCompensation, "EV", update.ExposureCompensation, rules.ExposureCompensation, outcomes) is not null)
                {
                    await camera.SetExposureCompensationAsync(evNom, evDenom, ct).ConfigureAwait(false);
                }

                // Roadmap 3.3: same "only send what's actually set" shape as everything above, reusing the
                // exact protocol calls/mappers the standalone SetWhiteBalanceAsync/etc. methods already use -
                // batched into this one session instead of six more connect/disconnect round-trips.
                if (Allowed(update.WhiteBalance, "White balance", rules.WhiteBalance) is { } whiteBalance)
                {
                    await camera.SetWhiteBalanceModeAsync(ToProtocolWhiteBalance(whiteBalance), ct).ConfigureAwait(false);
                }

                if (Allowed(update.AeMetering, "Metering", rules.AeMetering) is { } aeMetering)
                {
                    await camera.SetAeMeteringModeAsync((uint)aeMetering, ct).ConfigureAwait(false);
                }

                if (Allowed(update.AutoFocusMode, "AF mode", rules.AutoFocusMode) is { } autoFocusMode)
                {
                    await camera.SetAfModeAsync((uint)autoFocusMode + 1, ct).ConfigureAwait(false);
                }

                if (Allowed(update.DriveMode, "Drive mode", rules.DriveMode) is { } driveMode)
                {
                    await camera.SetDriveModeAsync((uint)driveMode, ct).ConfigureAwait(false);
                }

                if (Allowed(update.FlashMode, "Flash", rules.FlashMode) is { } flashMode)
                {
                    await camera.SetFlashModeAsync(ToProtocolFlashMode(flashMode), ct).ConfigureAwait(false);
                }

                if (Allowed(update.ColorSpace, "Color space", rules.ColorSpace) is { } colorSpace)
                {
                    await camera.SetColorSpaceAsync((uint)colorSpace, ct).ConfigureAwait(false);
                }

                // One status read, in this same session, instead of a second connect/disconnect round-trip
                // just to refresh the UI (audit P1-3).
                var after = await ReadStatusAsync(camera, ct).ConfigureAwait(false);
                var sent = new CameraSettingsUpdate
                {
                    JpegImageTone = Allowed(update.JpegImageTone, null, rules.ImageTone),
                    JpegQuality = Allowed(update.JpegQuality, null, rules.JpegQuality),
                    JpegResolution = Allowed(update.JpegResolution, null, rules.JpegResolution),
                    ShutterSpeed = rules.ShutterSpeed.IsSettable ? update.ShutterSpeed : null,
                    Aperture = rules.Aperture.IsSettable ? update.Aperture : null,
                    Iso = rules.Iso.IsSettable ? update.Iso : null,
                    ExposureCompensation = rules.ExposureCompensation.IsSettable ? update.ExposureCompensation : null,
                    AutoFocusMode = Allowed(update.AutoFocusMode, null, rules.AutoFocusMode),
                    DriveMode = Allowed(update.DriveMode, null, rules.DriveMode),
                    WhiteBalance = Allowed(update.WhiteBalance, null, rules.WhiteBalance),
                    AeMetering = Allowed(update.AeMetering, null, rules.AeMetering),
                    FlashMode = Allowed(update.FlashMode, null, rules.FlashMode),
                    ColorSpace = Allowed(update.ColorSpace, null, rules.ColorSpace)
                };
                return new CameraSettingsResult
                {
                    Success = true,
                    Status = after,
                    SettingOutcomes = [.. outcomes, .. SettingsReadback.Outcomes(sent, after)]
                };

                // A pick the dial's mode does not let the app set is recorded as skipped (once - field is null on the
                // second, outcome-free pass that only rebuilds what was sent).
                T? Allowed<T>(T? value, string? field, ParameterRule rule) where T : struct
                {
                    if (value is not { } picked || rule.IsSettable)
                    {
                        return value;
                    }

                    if (field is not null)
                    {
                        outcomes.Add(new SettingOutcome(field, picked.ToString()!, null, SettingOutcomeKind.Skipped, rule.Reason));
                    }

                    return null;
                }
            }, "apply settings", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PentaxTransportException or PentaxProtocolException)
        {
            return Invalid(ex.Message);
        }
        catch (OperationCanceledException)
        {
            return Invalid("Cancelled or timed out.");
        }

        static CameraSettingsResult Invalid(string message) => new() { Success = false, ErrorMessage = message };
    }

    public Task<bool> SetDriveModeAsync(DriveMode mode, CancellationToken cancellationToken = default) =>
        // DriveMode's member order matches pslr_drive_mode_t exactly (pentax_scsi_protocol.md section 3.11).
        RunSettingAsync((camera, ct) => camera.SetDriveModeAsync((uint)mode, ct), "set drive mode", cancellationToken);

    public Task<bool> SetFlashModeAsync(FlashMode mode, CancellationToken cancellationToken = default) =>
        RunSettingAsync((camera, ct) => camera.SetFlashModeAsync(ToProtocolFlashMode(mode), ct), "set flash mode", cancellationToken);

    public Task<bool> SetWhiteBalanceAsync(WhiteBalanceMode mode, CancellationToken cancellationToken = default) =>
        RunSettingAsync((camera, ct) => camera.SetWhiteBalanceModeAsync(ToProtocolWhiteBalance(mode), ct), "set white balance", cancellationToken);

    public Task<bool> SetAutoFocusModeAsync(AutoFocusMode mode, CancellationToken cancellationToken = default) =>
        // pslr_af_mode_t is MF=0, AF.S=1, AF.C=2, AF.A=3 - our enum has no MF, so it's offset by one.
        RunSettingAsync((camera, ct) => camera.SetAfModeAsync((uint)mode + 1, ct), "set AF mode", cancellationToken);

    public Task<bool> SetAeMeteringAsync(AeMetering mode, CancellationToken cancellationToken = default) =>
        // AeMetering's member order matches pslr_ae_metering_t exactly.
        RunSettingAsync((camera, ct) => camera.SetAeMeteringModeAsync((uint)mode, ct), "set AE metering", cancellationToken);

    public Task<bool> SetColorSpaceAsync(ColorSpace colorSpace, CancellationToken cancellationToken = default) =>
        // ColorSpace's member order (sRGB=0, AdobeRGB=1) matches pslr_color_space_t exactly.
        RunSettingAsync((camera, ct) => camera.SetColorSpaceAsync((uint)colorSpace, ct), "set color space", cancellationToken);

    public Task<bool> SetAfPointSelectAsync(AutoFocusPointSelect mode, CancellationToken cancellationToken = default) =>
        RunSettingAsync((camera, ct) => camera.SetAfPointSelectAsync(ToProtocolAfPointSelect(mode), ct), "set AF point select", cancellationToken);

    public Task<bool> SetAfPointAsync(AfPoint point, CancellationToken cancellationToken = default) =>
        // AfPoint's members are already the exact pslr_af11_point_t bitmask values, so no mapping needed.
        RunSettingAsync((camera, ct) => camera.SetAfPointAsync((uint)point, ct), "set AF point", cancellationToken);

    public Task<bool> PressGreenButtonAsync(CancellationToken cancellationToken = default) =>
        RunSettingAsync(async (camera, ct) =>
        {
            await camera.PressGreenButtonAsync(ct).ConfigureAwait(false);
            return (byte)0x00;
        }, "press green button", cancellationToken);

    public Task<bool> TriggerAutoFocusAsync(CancellationToken cancellationToken = default) =>
        RunSettingAsync(async (camera, ct) =>
        {
            // Half-press (fullPress: false) is the same AF-drive command CaptureAsync already sends when
            // AutoFocusBeforeShot is set - exposed standalone here so a hotkey/button can rack focus and let
            // the photographer check it without also firing the shutter (roadmap 3.1's "F" hotkey).
            await camera.PressShutterAsync(fullPress: false, ct).ConfigureAwait(false);
            return (byte)0x00;
        }, "trigger autofocus", cancellationToken);

    public Task<bool> SetAeLockAsync(bool locked, CancellationToken cancellationToken = default) =>
        RunSettingAsync(async (camera, ct) =>
        {
            await camera.SetAeLockAsync(locked, ct).ConfigureAwait(false);
            return (byte)0x00;
        }, locked ? "AE lock" : "AE unlock", cancellationToken);

    public Task<bool> PressDustRemovalAsync(CancellationToken cancellationToken = default) =>
        RunSettingAsync(async (camera, ct) =>
        {
            await camera.PressDustRemovalAsync(ct).ConfigureAwait(false);
            return (byte)0x00;
        }, "dust removal", cancellationToken);

    // ----------------------------------------------------------------------------------------------

    /// <summary>Polls `[02 00] Get Buffer Status` until a bit becomes set that wasn't already set in
    /// <paramref name="maskBefore"/> (captured immediately before the shutter press), and returns its index.
    /// Ignoring already-set bits (the naive "lowest set bit" approach this replaced) is what makes this safe
    /// when a previous, undownloaded image is already sitting in the camera - audit P0-2.</summary>
    /// <summary>Capture-process redesign, stage D: returns <paramref name="value"/> when <paramref name="rule"/> lets the app set
    /// it; otherwise records a <see cref="SettingOutcomeKind.Skipped"/> outcome with the rule's reason and returns null.</summary>
    internal static string? WriteIf(bool requested, string field, string? value, ParameterRule rule, List<SettingOutcome> outcomes)
    {
        if (!requested || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (rule.IsSettable)
        {
            return value.Trim();
        }

        outcomes.Add(new SettingOutcome(field, value.Trim(), null, SettingOutcomeKind.Skipped, rule.Reason));
        return null;
    }

    /// <summary>An auto-ISO bound as the body holds it, for passing back unchanged; 0 when the status had none (the value
    /// this service always sent before stage D).</summary>
    internal static uint AutoIsoBound(int? reported) => reported is > 0 ? (uint)reported.Value : 0;

    /// <summary>Direct port of pktriggercord-cli's exposure-compensation parsing (sscanf("%f%c", &F, &C)==1:
    /// the whole string is a plain float, nothing trailing -> nom=10*F, denom=10), plus range validation and
    /// a false return instead of a silent 0/0 "reset EV" default on bad input (audit P1-1).</summary>
    internal static bool TryParseExposureCompensation(string value, out int nominator, out int denominator)
    {
        nominator = denominator = 0;
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ev) || !double.IsFinite(ev) || ev is < -2.0 or > 2.0)
        {
            return false;
        }

        nominator = (int)Math.Round(ev * 10);
        denominator = 10;
        return true;
    }

    /// <summary>Direct port of pslr_utils.c's parse_shutter_speed(): "1/60" -> (1,60); "30" -> (30,1);
    /// "0.5"/"1.3" -> a reduced tenths fraction ((1,2) / (13,10)), not raw thousandths - the audit flags that
    /// the original pkTriggerCord port's firmware may expect already-reduced fractions, so reducing here is a
    /// safe normalization either way. Returns false (never 0/0 or some other nonsense default) on bad input,
    /// so invalid text never reaches the camera (audit P1-1).</summary>
    internal static bool TryParseShutterSpeed(string value, out int nominator, out int denominator)
    {
        nominator = denominator = 0;

        var slashIndex = value.IndexOf('/');
        if (slashIndex > 0
            && int.TryParse(value[..slashIndex], NumberStyles.Integer, CultureInfo.InvariantCulture, out var nom)
            && int.TryParse(value[(slashIndex + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var denom)
            && nom > 0 && denom > 0)
        {
            Reduce(nom, denom, out nominator, out denominator);
            return true;
        }

        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole) && whole > 0)
        {
            nominator = whole;
            denominator = 1;
            return true;
        }

        // Audit 2 Dec 2026: "NaN"/"Infinity", a value beyond int range, or one under 0.05 s (rounds to 0 tenths -> 0/1 sent to the
        // camera) used to get past `seconds > 0`. Under 0.05 s is written as a fraction ("1/250").
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            && seconds is >= 0.05 and <= 100_000)
        {
            Reduce((int)Math.Round(seconds * 10), 10, out nominator, out denominator);
            return true;
        }

        return false;
    }

    /// <summary>Direct port of pslr_utils.c's parse_aperture(): "5.6" -> (56, 10) -> reduced to (28, 5).
    /// Returns false (never a 0/10 "wide open-ish" default) outside the K200D's real f/0.8-f/100 range or on
    /// unparseable input (audit P1-1).</summary>
    internal static bool TryParseAperture(string value, out int nominator, out int denominator)
    {
        nominator = denominator = 0;
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var fNumber) || !double.IsFinite(fNumber) || fNumber is < 0.8 or > 100)
        {
            return false;
        }

        Reduce((int)Math.Round(fNumber * 10), 10, out nominator, out denominator);
        return true;
    }

    private static void Reduce(int nominator, int denominator, out int reducedNominator, out int reducedDenominator)
    {
        var g = Gcd(nominator, denominator);
        reducedNominator = nominator / g;
        reducedDenominator = denominator / g;
    }

    private static int Gcd(int a, int b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        return a == 0 ? 1 : a;
    }
}
