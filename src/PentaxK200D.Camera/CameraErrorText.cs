using PentaxK200D.Core.Localization;

namespace PentaxK200D.Camera.Services;

/// <summary>
/// FR v1.0 FR-DIA-03 (21 Nov 2026): turns the transport's and the protocol's technical failure text (SCSI status bytes,
/// sense data, Win32 numbers, the camera's S1 byte) into what a photographer can act on. The original text is untouched
/// in <c>LastCaptureError</c>, the Log page and the journal - only the popup shows this version. A message the service
/// already wrote for people (no technical marker in it) is returned as it is. The same message prefixes as
/// <see cref="CameraFailureClassifier"/> are recognised; keep the two in step when the transport's wording changes.
/// </summary>
public static class CameraErrorText
{
    private const string SeeLog = " The technical message is on the Log page.";

    internal const string LinkText =
        "The camera stopped answering over USB. Check the cable at both ends and that the camera is switched on with good "
        + "batteries, then try again." + SeeLog;

    internal const string RefusedText =
        "The camera refused the command - it is usually busy: still writing the last frame, showing a menu or the playback "
        + "screen, or the mode dial is between positions. Close the camera's menu, wait a moment and try again." + SeeLog;

    /// <summary>Added by the service to a refused autofocus half-press. Field run 1 Dec 2026 (TRACE): the K200D answered the half-press
    /// with S1=0x82 after about 2 s of searching, five times in a row, and then focused in 0.3 s - the refusal means "no focus",
    /// not "busy". ⚠ Hardware-unverified: the 0x82 is read as "could not focus" from that trace alone.</summary>
    internal const string AutofocusPressMarker = "(autofocus half-press)";

    internal const string AutofocusRefusedText =
        "The camera did not focus - it refused the autofocus after searching. Check that the subject has contrast and "
        + "is not closer than the lens can focus, and that there is enough light; or focus by hand "
        + "and turn off 'Autofocus before each shot', then try again." + SeeLog;

    internal const string RefusedSettingText =
        "The camera refused the setting - the value may not be allowed at this mode dial position or with this lens (aperture "
        + "ring not on A, a value the lens cannot reach), or the camera is busy with a menu, the playback screen or the last "
        + "frame. Check the dial and the value, then try again." + SeeLog;

    internal const string AccessDeniedText =
        "Windows refused access to the camera. The camera helper needs administrator rights: answer Yes when Windows asks "
        + "about it (press Refresh to be asked again). If no prompt appears, close other programs that use the camera's drive."
        + SeeLog;

    /// <summary>The service's message when the shutter was pressed but no new frame reached the buffer. Its wording keeps
    /// "rejected" so <see cref="CameraFailureClassifier"/> still reads it as a refusal, not a lost link.</summary>
    public const string NoFramePrefix = "Shutter fired, but no new buffer became occupied (camera may have rejected the shot).";

    /// <summary>The service's message when the USB link dropped for a moment after the press and the camera answered again,
    /// but holds no new frame (capture-process redesign, stage D). Not a lost link - the camera is there.</summary>
    public const string LinkHiccupNoFrame =
        "The camera link dropped for a moment after the shutter (SCSI status 0x02). The camera answered again, but no new "
        + "frame is in its buffer - the shot was not taken.";

    /// <summary>Capture-process redesign, stage D: <see cref="NoFramePrefix"/> plus the likely reason, from the body state read
    /// in the same session. Field run 21 Nov 2026 (TRACE): Auto Picture with AF.S and no AF before the shot did not fire,
    /// and neither did a body whose settings were being changed by hand at that moment. ⚠ The reason is an inference from
    /// those two cases, so it says "probably".</summary>
    public static string NoFrame(PentaxK200D.Core.Models.ModeDial dial, PentaxK200D.Core.Models.AutoFocusMode? afMode, bool autoFocusBeforeShot)
    {
        if (!autoFocusBeforeShot && PentaxK200D.Camera.Workflow.ParameterAvailability.IsAutomaticPosition(dial))
        {
            return NoFramePrefix + $" In {PentaxK200D.Camera.Workflow.ParameterAvailability.DialName(dial)} the camera probably could not "
                   + "focus - it fires only once it has. Turn on AF before the shot, or focus by hand with the lens on MF.";
        }

        if (!autoFocusBeforeShot && afMode == PentaxK200D.Core.Models.AutoFocusMode.AfS)
        {
            return NoFramePrefix + " In AF.S the camera fires only once it has focused - it probably could not. Turn on AF "
                   + "before the shot, or focus by hand with the lens on MF.";
        }

        return NoFramePrefix + " Check that the camera is not showing a menu or the playback screen, and that nobody is "
               + "changing its settings during the shot.";
    }

    private static string Shown(string english) =>
        Loc.Language == UiLanguage.English ? english : Loc.T(english == AccessDeniedText
            ? Loc.K("Windows refused access to the camera. The camera helper needs administrator rights: answer Yes when Windows asks about it (press Refresh to be asked again). If no prompt appears, close other programs that use the camera's drive. The technical message is on the Log page.")
            : english == LinkText
                ? Loc.K("The camera stopped answering over USB. Check the cable at both ends and that the camera is switched on with good batteries, then try again. The technical message is on the Log page.")
                : english == AutofocusRefusedText
                ? Loc.K("The camera did not focus - it refused the autofocus after searching. Check that the subject has contrast and is not closer than the lens can focus, and that there is enough light; or focus by hand and turn off 'Autofocus before each shot', then try again. The technical message is on the Log page.")
                : english == RefusedSettingText
                    ? Loc.K("The camera refused the setting - the value may not be allowed at this mode dial position or with this lens (aperture ring not on A, a value the lens cannot reach), or the camera is busy with a menu, the playback screen or the last frame. Check the dial and the value, then try again. The technical message is on the Log page.")
                    : Loc.K("The camera refused the command - it is usually busy: still writing the last frame, showing a menu or the playback screen, or the mode dial is between positions. Close the camera's menu, wait a moment and try again. The technical message is on the Log page."));

    public static string ForPhotographer(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return raw;
        }

        var text = raw.Trim();
        if (text.StartsWith("Access denied to the camera", StringComparison.OrdinalIgnoreCase))
        {
            return Shown(AccessDeniedText);
        }

        if (text.StartsWith("SCSI pass-through failed", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("SCSI command failed with status", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("Short SCSI transfer", StringComparison.OrdinalIgnoreCase))
        {
            return Shown(LinkText);
        }

        // Review 22 Nov 2026: PslrSession's "Camera rejected command Set ISO: S1=0x81." - a refused setting is as often a value
        // the dial position or the lens does not allow as a busy camera.
        if (text.StartsWith("Camera rejected command set ", StringComparison.OrdinalIgnoreCase)
            && !text.StartsWith("Camera rejected command set connect", StringComparison.OrdinalIgnoreCase))
        {
            return Shown(RefusedSettingText);
        }

        if (text.Contains(AutofocusPressMarker, StringComparison.Ordinal))
        {
            return Shown(AutofocusRefusedText);
        }

        if (text.Contains("S1=0x", StringComparison.OrdinalIgnoreCase))
        {
            return Shown(RefusedText);
        }

        return raw;
    }
}
