using System.Text.Json.Nodes;

namespace PentaxK200D.Core.Models.Sessions;

/// <summary>
/// Per-session <em>application</em> options, persisted in <c>session.json</c> under <c>options</c>
/// (photo-sessions design §4.2 / stage 1). Camera settings (mode, WB, ...) are deliberately not here: the
/// body is their source of truth and they can change from its own dials.
/// <para>Defaults mirror today's <c>CaptureViewModel</c> defaults so a new session behaves like the app does now.</para>
/// </summary>
public sealed record SessionOptions
{
    /// <summary>Blank keeps the timestamp naming; otherwise frames are named <c>{prefix}_####</c> (roadmap 3.1).
    /// The next number is still derived from the files, never stored (design §4.1).</summary>
    public string NamePrefix { get; init; } = string.Empty;

    public bool PlayCaptureSound { get; init; } = true;

    public bool AutoOpenInExternalApp { get; init; }

    /// <summary>Keep test shots in the session's <c>_test</c> subfolder (roadmap A5).</summary>
    public bool KeepTestShots { get; init; }

    public CaptureFileFormat FileFormat { get; init; } = CaptureFileFormat.Jpeg;

    public bool SaveJpegCompanion { get; init; }

    /// <summary>Plan 3 (subject region): the subject region drawn for this shoot, in native-frame fractions; the next frames
    /// are analysed with it. Null: none drawn (the AF point's region is used).</summary>
    public PentaxK200D.Core.Models.Analysis.RegionOfInterest? AnalysisRegion { get; init; }

    /// <summary>FR v1.0 FR-CAP-04 (21 Nov 2026): seconds Capture waits before the shutter, 0-60.</summary>
    public int ShutterDelaySeconds { get; init; }

    /// <summary>FR v1.0 FR-AUT-03 (21 Nov 2026): the ISO-bracket text of the sequence options ("100, 400, 1600"); empty = none.</summary>
    public string IsoBracket { get; init; } = string.Empty;

    /// <summary>ONNX plan v7 T6.9: the genre this shoot's advice is judged for (Any = Auto); null = the Settings default.</summary>
    public PentaxK200D.Core.Models.Analysis.AdviceGenre? AdviceGenre { get; init; }

    /// <summary>Rules R6 (docs/rules-integration-plan.md §8.4): the shoot's intent, set by hand; null = none.</summary>
    public PentaxK200D.Core.Models.Analysis.ShootIntent? Intent { get; init; }

    /// <summary>Rules mode RM-A2: the id of the style pack (<c>"activation": "onSelect"</c>) chosen for this shoot - one per session;
    /// null = none. Kept even while that pack is not installed (the picker then shows "(missing style)").</summary>
    public string? StylePackId { get; init; }

    /// <summary>Fields of the <c>options</c> object this version does not know, kept verbatim and written back
    /// on save (design §4.2: unknown fields are preserved for version compatibility). Null when there are none.</summary>
    public JsonObject? ExtensionData { get; init; }
}
