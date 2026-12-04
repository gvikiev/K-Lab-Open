using System.Globalization;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Workflow;

/// <summary>
/// Capture-process redesign, stage E (plan section 1.3 #9, MANUAL p.62-65, p.134, p.247): what the app says about the
/// K200D's built-in flash. The camera reports the flash mode (field-findings block 2) but not whether the flash is raised, so these are
/// hints, never a state: in P/Sv/Tv/Av/M/B the photographer raises the flash by hand (writing a flash mode does not raise
/// it - TRACE), Auto Picture and the other Picture modes pop it up by themselves in low light, Flash OFF never fires it;
/// and a flash shot syncs at 1/180 s at most (1/90 s with trailing-curtain sync - TRACE: status 0x12B 180 -> 90).
/// </summary>
public static class FlashHints
{
    /// <summary>The K200D's X-sync speed (MANUAL p.247).</summary>
    public const double SyncSeconds = 1.0 / 180;

    /// <summary>The sync limit with trailing-curtain sync (TRACE 21 Nov 2026: status 0x12B went 180 -> 90).</summary>
    public const double TrailingCurtainSyncSeconds = 1.0 / 90;

    /// <summary>One line under the Flash field: who raises the built-in flash at this dial position.</summary>
    public static string RaiseHint(ModeDial dial) => dial switch
    {
        ModeDial.FlashOff => "Flash OFF: the built-in flash never fires in this dial position.",
        ModeDial.Program or ModeDial.SensitivityPriority or ModeDial.ShutterPriority or ModeDial.AperturePriority
            or ModeDial.Manual or ModeDial.Bulb =>
            $"In {ParameterAvailability.DialName(dial)} raise the built-in flash by hand (flash button) - setting a flash mode does not raise it.",
        ModeDial.Unknown => "In P, Sv, Tv, Av and M the built-in flash is raised by hand; the Picture modes pop it up themselves in low light.",
        _ => $"{ParameterAvailability.DialName(dial)} pops the built-in flash up by itself in low light (Auto flash modes).",
    };

    /// <summary>The sync warning for a shutter speed the app will send, or null when it is at or slower than the sync limit
    /// (or not a parseable speed). The flash state is unknown, so it is phrased "if the flash fires" and never refuses.</summary>
    public static string? SyncWarning(string? shutter, FlashMode? pendingFlashMode = null)
    {
        if (!ShutterBracketing.TryParseSeconds(shutter, out var seconds) || seconds <= 0)
        {
            return null;
        }

        var limit = pendingFlashMode == FlashMode.TrailingCurtain ? TrailingCurtainSyncSeconds : SyncSeconds;
        if (seconds >= limit * 0.999)
        {
            return null;
        }

        var limitText = string.Create(CultureInfo.InvariantCulture, $"1/{Math.Round(1 / limit)}");
        return $"Faster than the flash sync speed: if the flash fires, the K200D uses {limitText} s at most"
               + (pendingFlashMode == FlashMode.TrailingCurtain ? " (trailing-curtain sync)" : " (1/90 s with trailing-curtain sync)")
               + " - lower the shutter speed or lower the flash.";
    }
}
