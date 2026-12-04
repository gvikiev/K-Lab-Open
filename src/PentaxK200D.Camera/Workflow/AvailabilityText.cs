using PentaxK200D.Core.Localization;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Workflow;

/// <summary>
/// Capture-process redesign, stage E (plan: "set by camera (Auto Picture)", "turn dial to Tv/M", "aperture ring not on A"): the
/// short words the Capture page shows for a value the app cannot set right now - on an exposure tile (<see cref="Chip"/>) and
/// under a field label (<see cref="FieldHint"/>). The full sentence stays in <see cref="ParameterRule.Reason"/> (the tooltip).
/// A value nobody has checked on a body yet (<see cref="Availability.Unverified"/>, the "?" of the plan's table) says so where
/// it is seen, not only in the tooltip.
/// </summary>
public static class AvailabilityText
{
    /// <summary>The dial position in a few letters: "Auto Picture", "SCN", "Tv", "M".</summary>
    public static string ShortDial(ModeDial dial) => dial switch
    {
        ModeDial.Unknown => Loc.T("unknown mode"),
        ModeDial.AutoPicture => "Auto Picture",
        ModeDial.NightScenePortrait => "Night Portrait",
        ModeDial.MovingObject => "Moving Object",
        ModeDial.FlashOff => "Flash OFF",
        ModeDial.Scene => "SCN",
        ModeDial.Program => "P",
        ModeDial.SensitivityPriority => "Sv",
        ModeDial.ShutterPriority => "Tv",
        ModeDial.AperturePriority => "Av",
        ModeDial.Manual => "M",
        ModeDial.Bulb => "B",
        _ => dial.ToString()
    };

    /// <summary>The tile's source chip for a value the app cannot set: who decides, and in which dial position.</summary>
    public static string Chip(ParameterRule rule, ModeDial dial)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Availability switch
        {
            Availability.NotInThisMode => Loc.F("n/a in {0}", ShortDial(dial)),
            Availability.NotWithThisLens => Loc.T("aperture ring not on A"),
            Availability.Unverified => Loc.F("not checked ({0})", ShortDial(dial)),
            _ => Loc.F("set by camera ({0})", ShortDial(dial))
        };
    }

    /// <summary>The line under a field label while the field is disabled.</summary>
    public static string FieldHint(ParameterRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Availability switch
        {
            Availability.NotInThisMode => Loc.T("not in this mode"),
            Availability.NotWithThisLens => Loc.T("lens ring off A"),
            Availability.Unverified => Loc.T("not checked yet"),
            _ => Loc.T("set by camera")
        };
    }
}
