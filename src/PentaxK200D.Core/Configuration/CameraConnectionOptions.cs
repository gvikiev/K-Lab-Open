namespace PentaxK200D.Core.Configuration;

/// <summary>
/// Everything needed to talk to the camera via the native Pentax.Pslr protocol port. Persisted as app settings.
/// </summary>
public sealed class CameraConnectionOptions
{
    /// <summary>How long to wait for the camera to respond before giving up, in seconds.</summary>
    public int TimeoutSeconds { get; set; } = 15;

    /// <summary>Where captured images are downloaded to.</summary>
    public string OutputDirectory { get; set; } = string.Empty;

    /// <summary>App preference stored in settings.json beside the connection options (18 Nov 2026 UX audit 4.5): play a
    /// system sound when the camera link is lost or restored, a sequence ends or pauses, or a long Bulb exposure ends.
    /// Not used by the camera service.</summary>
    public bool AlertSounds { get; set; } = true;

    /// <summary>FR v1.0 FR-TRF-07 (21 Nov 2026): warn when the session folder's drive has less than this many GB free
    /// (0 = no warning; the hard floor still refuses a shot that may not fit). App preference, not used by the camera service.</summary>
    public int LowDiskWarningGb { get; set; } = 1;

    /// <summary>FR v1.0 FR-TRF-09 (21 Nov 2026): a second copy of every kept frame goes to &lt;this&gt;\&lt;session folder name&gt;;
    /// empty = no backup copy. App preference, not used by the camera service.</summary>
    public string BackupFolder { get; set; } = string.Empty;

    /// <summary>FR v1.0 FR-CAP-02 / FR-APP-03 (21 Nov 2026): the Capture page's keys (WPF key names; rules in
    /// PentaxK200D.Camera.Workflow.HotkeyRules). App preference, not used by the camera service.</summary>
    public string CaptureKey { get; set; } = "Space";

    public string TestShotKey { get; set; } = "T";

    public string AutoFocusKey { get; set; } = "F";

    /// <summary>The Capture page's "Autofocus before each shot" box, kept between runs until the photographer changes it again
    /// (beta audit 4 Dec 2026: with a manual lens it must stay off). On for a settings file that does not mention it. App
    /// preference, not used by the camera service - the shot request carries the value.</summary>
    public bool AutoFocusBeforeShot { get; set; } = true;

    /// <summary>FR v1.0 FR-PRV-05 (21 Nov 2026): luma (0-255) from which the preview's clipping overlay marks a highlight.
    /// Display only - the analysis' own clipping metrics keep their fixed, versioned thresholds.</summary>
    public int OverlayHighlightLevel { get; set; } = 250;

    /// <summary>FR v1.0 FR-PRV-05: luma up to which the clipping overlay marks a blocked shadow. Display only.</summary>
    public int OverlayShadowLevel { get; set; } = 5;

    /// <summary>The app's language (docs/localization-plan-2026-11-28.md): "ru", "en", or empty = as Windows. Read when the app
    /// starts. App preference, not used by the camera service.</summary>
    public string UiLanguage { get; set; } = string.Empty;
}
