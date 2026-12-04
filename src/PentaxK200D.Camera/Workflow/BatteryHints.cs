using System.Globalization;

namespace PentaxK200D.Camera.Workflow;

/// <summary>Battery stage 3b: a coarse, approximate level from the rest byte - never a percentage.</summary>
public enum BatteryGauge
{
    /// <summary>Rest reading at or below <see cref="BatteryHints.LowFromRest"/> - 1: the body is about to switch off.</summary>
    Critical,
    Low,
    PartlyUsed,
    Full,
}

/// <summary>
/// Battery stages 3a/3b (21 Nov 2026): what the app says about the K200D's raw battery bytes - the reading itself, an
/// approximate four-step level from it (<see cref="Gauge"/>), and one sentence when the camera drops off USB after a low
/// reading. Evidence (TRACE, one set of NiMH cells): rest byte 157 fresh, 132 with the LCD at half, 129 on a long series'
/// plateau, about 121 right before the body switched off - and with the battery indicator blinking the camera did not come
/// back on USB at all. ⚠ Hardware-unverified beyond those cells: the thresholds are provisional, alkaline/lithium cells
/// and a second body may read differently - the UI always says "approximate" and keeps the raw reading next to the level.
/// </summary>
public static class BatteryHints
{
    /// <summary>A rest reading at or below this is "close to switch-off" (between the 129 plateau and the ~121 cut-off).</summary>
    public const int NearCutoffRest = 126;

    /// <summary>Stage 3b thresholds on the rest byte (battery plan section 10, provisional): at or above this is "full"
    /// (fresh cells read 155-157 and lose about 2 counts per 20 frames).</summary>
    public const int FullFromRest = 146;

    /// <summary>At or above this (and below <see cref="FullFromRest"/>) is "partly used"; the LCD's half read 132-135.</summary>
    public const int PartlyUsedFromRest = 134;

    /// <summary>At or above this (and below <see cref="PartlyUsedFromRest"/>) is "low" - NiMH sit on a ~129 plateau here for
    /// a long series; below it is <see cref="BatteryGauge.Critical"/> (switch-off came at about 121).</summary>
    public const int LowFromRest = 124;

    /// <summary>The approximate level for a rest reading; null when there is no reading.</summary>
    public static BatteryGauge? Gauge(int? rest) => rest switch
    {
        null => null,
        >= FullFromRest => BatteryGauge.Full,
        >= PartlyUsedFromRest => BatteryGauge.PartlyUsed,
        >= LowFromRest => BatteryGauge.Low,
        _ => BatteryGauge.Critical,
    };

    public static string GaugeText(BatteryGauge gauge) => gauge switch
    {
        BatteryGauge.Full => "Full",
        BatteryGauge.PartlyUsed => "Partly used",
        BatteryGauge.Low => "Low",
        _ => "Nearly flat",
    };

    /// <param name="afterShot">True when the reading was taken right after a shot: the cells were still under load, so it
    /// reads low; the next status refresh replaces it.</param>
    public static string ToolTip(int? rest, int? load, bool afterShot = false)
    {
        if (rest is null)
        {
            // Since stage 3a the K200D's status does carry the reading (0x168/0x169), so null only means "none read yet".
            return "No battery reading from the camera yet: it comes with the camera's status once the camera is connected (Refresh). "
                   + "Until then check the camera's own LCD; use fresh AA cells or the AC adapter for long sessions.";
        }

        return $"Battery (approximate): {GaugeText(Gauge(rest)!.Value)}. Reading from the camera (uncalibrated): {Reading(rest.Value, load)}. "
               + "It follows the cells' voltage - higher is fuller; on the test NiMH cells it was about 157 when fresh, 132 at the LCD's "
               + "half and 121 just before the camera switched off. The level is estimated from that one set of cells: not a "
               + "percentage, and alkaline or lithium cells read differently. The camera's own LCD is still the reference."
               + (afterShot ? " Read right after a shot, with the cells still under load, so it is a little low - Refresh for a reading at rest." : string.Empty)
               + (rest <= NearCutoffRest ? " This reading is close to where the camera switches off." : string.Empty);
    }

    /// <summary>One line for the status panel's Battery row: the approximate level plus the last raw reading, or what to do
    /// while there is none. The reading is kept across a lost link, hence "last".</summary>
    public static string RowText(int? rest, int? load, bool afterShot = false)
    {
        if (rest is null)
        {
            return "No reading yet - it comes with the camera's status. Use fresh AA cells or the AC adapter for long sessions.";
        }

        var level = GaugeText(Gauge(rest)!.Value);
        return $"{level} (approximate) - last reading {Reading(rest.Value, load)} (uncalibrated, about 157 fresh, 121 at switch-off)"
               + (afterShot ? ", taken right after a shot" : string.Empty)
               + ".";
    }

    /// <summary>The extra first sentence for "the camera does not respond" when the last rest reading was low; null otherwise.</summary>
    public static string? LinkLostHint(int? lastRest) =>
        lastRest is { } rest && rest <= NearCutoffRest
            ? string.Create(CultureInfo.InvariantCulture, $"The batteries were nearly flat (last reading {rest}) - with its battery indicator blinking the K200D drops off USB.")
              + " Recharge or replace them, then switch the camera on again."
            : null;

    private static string Reading(int rest, int? load) => load is { } l
        ? string.Create(CultureInfo.InvariantCulture, $"{rest} at rest / {l} under load")
        : rest.ToString(CultureInfo.InvariantCulture);
}
