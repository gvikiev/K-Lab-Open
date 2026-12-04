using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Workflow;

/// <summary>What the user may set in an exposure mode (K200D user manual p.85-97, p.101). One table, tested.</summary>
public sealed record ExposureModeCapabilities(
    bool CanSetShutterSpeed,
    bool CanSetAperture,
    bool CanSetExposureCompensation,
    bool CanUseAeLock,
    bool CanSetBulbDuration,
    bool CanPressDustRemoval);

/// <summary>
/// 18 Nov 2026 UX audit, section 5 (ExposureConsole): the exposure-mode gating that used to be a switch inside
/// <c>CaptureViewModel</c>, moved here unchanged so it can be tested without WPF.
/// <para>
/// Bulb: the shutter stays open for as long as the host asks (<c>CaptureRequest.BulbDuration</c>), not a speed value; EV
/// compensation and AE lock are "not available" in Bulb per the manual (p.97, p.101) - both confirmed on real hardware
/// (2026-11-14); dust removal is warned against by the manual while in Bulb.
/// </para>
/// </summary>
public static class ExposureModeRules
{
    public static ExposureModeCapabilities For(ExposureMode mode) => mode switch
    {
        ExposureMode.Program => new(false, false, true, true, false, true),
        ExposureMode.SensitivityPriority => new(false, false, true, true, false, true),
        ExposureMode.ShutterPriority => new(true, false, true, true, false, true),
        ExposureMode.AperturePriority => new(false, true, true, true, false, true),
        ExposureMode.Manual => new(true, true, false, true, false, true),
        ExposureMode.Bulb => new(false, true, false, false, true, false),
        _ => new(false, false, true, true, false, true)
    };
}
