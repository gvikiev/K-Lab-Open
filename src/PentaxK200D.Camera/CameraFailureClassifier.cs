namespace PentaxK200D.Camera.Services;

/// <summary>What a failed camera operation means for the link (photo-sessions stage 3a / design §6.1).</summary>
public enum CameraFailureKind
{
    /// <summary>The camera was not found or the transport failed: the link is gone (cable out, batteries flat,
    /// camera switched off - the app cannot tell these apart, §6.1).</summary>
    LinkLost,

    /// <summary>The camera answered and refused this one command (<c>S1 = 0x81-0x83</c>) - a settings problem, the link
    /// is still there.</summary>
    Refused,

    /// <summary>Anything else: invalid input, a file that could not be saved, a timeout, a protocol oddity, access
    /// denied. Never treated as a lost link.</summary>
    Other
}

/// <summary>
/// Classifies the <c>ErrorMessage</c> text a failed <see cref="PentaxK200D.Core.Services.ICameraService"/> call returns
/// (photo-sessions stage 3a / §6.1). The service flattens transport and protocol exceptions into one message string,
/// so the only signal left is the wording of the messages <c>Pentax.Pslr</c> and the service produce. Deliberately
/// conservative: only the transport's own "camera not found" and "pass-through / SCSI transfer failed" messages count
/// as a lost link; a refusal, a timeout, access denied or anything unrecognised does not. A lost link pauses an interval
/// instead of stopping it (D4), so a false positive would leave a sequence waiting for a confirmation it does not need,
/// while a false negative only keeps today's F-03 stop rule.
/// <para>⚠ Hardware-unverified: which of these messages a pulled cable or flat batteries actually produce mid-operation
/// (hardware test plan S-01..S-04). If the wording in <c>WindowsScsiTransport</c> changes, update this and its tests.</para>
/// </summary>
public static class CameraFailureClassifier
{
    // Pentax.Pslr WindowsScsiTransport.CameraNotFoundMessage (accessDeniedOnPentaxVolume: false).
    private const string CameraNotFoundPrefix = "No Pentax camera found";

    // WindowsScsiTransport.PassThroughFailureMessage for any Win32 error except 5 (device removed, I/O error, ...).
    private const string PassThroughFailed = "SCSI pass-through failed";

    // WindowsScsiTransport.Exchange: non-zero ScsiStatus and short data-in transfer. ("Transport is not connected" is an
    // InvalidOperationException the service never turns into an ErrorMessage - photo-sessions stage 3a review 2.2.)
    private const string ScsiCommandFailedPrefix = "SCSI command failed with status";
    private const string ShortTransferPrefix = "Short SCSI transfer";

    // PentaxPslrCameraService.BulbDeviceLostMessage (review 21 Nov 2026): the volume vanished during a Bulb exposure.
    private const string BulbDeviceLostPrefix = "Camera disconnected during the Bulb exposure";

    // CameraBrokerClient.BrokerLostMessage: the elevated helper died while a call was running. Audit 29 Nov 2026 K4: it counts as a lost
    // link, so a Bulb exposure gets the "the shutter may have stayed open" instruction and no status read starts a new helper (a new
    // UAC prompt) first; an interval pauses instead of stopping.
    private const string HelperStoppedPrefix = "The camera helper process stopped unexpectedly";

    // CameraBrokerClient.HelperNotAnsweringMessage (audit K7): the helper is alive but answered nothing within the safety bound - to the
    // photographer the same as a lost link.
    private const string HelperNotAnsweringPrefix = "The camera helper is not answering";

    // WindowsScsiTransport.AccessDeniedMessage: the camera is there, the process is not elevated.
    private const string AccessDeniedPrefix = "Access denied to the camera";

    // PslrSession.WaitForResultAsync / ExecuteCommandAsync ("Camera rejected the command: ..." / "Camera rejected command
    // ...: S1=0x8n.") and the service's "camera may have rejected the shot".
    private const string Rejected = "rejected";

    /// <summary>Classifies a failure message. Null or empty text is <see cref="CameraFailureKind.Other"/>.</summary>
    public static CameraFailureKind Classify(string? errorMessage)
    {
        var message = errorMessage?.Trim();
        if (string.IsNullOrEmpty(message))
        {
            return CameraFailureKind.Other;
        }

        // Access denied first: its own text never matches the link patterns, but it must never be read as a refusal
        // or a lost link - the body is attached and answering, Windows refuses the process.
        if (message.StartsWith(AccessDeniedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return CameraFailureKind.Other;
        }

        if (message.StartsWith(CameraNotFoundPrefix, StringComparison.OrdinalIgnoreCase)
            || message.StartsWith(PassThroughFailed, StringComparison.OrdinalIgnoreCase)
            || message.StartsWith(ScsiCommandFailedPrefix, StringComparison.OrdinalIgnoreCase)
            || message.StartsWith(ShortTransferPrefix, StringComparison.OrdinalIgnoreCase)
            || message.StartsWith(BulbDeviceLostPrefix, StringComparison.OrdinalIgnoreCase)
            || message.StartsWith(HelperStoppedPrefix, StringComparison.OrdinalIgnoreCase)
            || message.StartsWith(HelperNotAnsweringPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return CameraFailureKind.LinkLost;
        }

        if (message.Contains(Rejected, StringComparison.OrdinalIgnoreCase))
        {
            return CameraFailureKind.Refused;
        }

        return CameraFailureKind.Other;
    }
}
