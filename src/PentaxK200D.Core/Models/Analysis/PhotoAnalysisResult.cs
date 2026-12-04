namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// Result of one analysis pass. Immutable: it is created on a background thread and then handed to whatever
/// thread wants to display it, so nothing here is mutable state.
/// <para>
/// <see cref="PrimaryFilePath"/> is always the capture's own file (the RAW master when one exists), and
/// <see cref="AnalyzedSourcePath"/> is the file the pixel metrics actually came from - those differ whenever
/// a RAW master was analysed through its JPEG companion or embedded preview. Keeping both, plus
/// <see cref="AnalyzedSourceKind"/>, means a result can never be misread as describing different pixels than
/// it does.
/// </para>
/// <para>
/// Analysis failures are reported in <see cref="Status"/>/<see cref="ErrorMessage"/>/<see cref="Diagnostics"/>
/// and never as an exception, so a failed analysis can never turn a saved shot into a failed capture.
/// </para>
/// </summary>
public sealed record PhotoAnalysisResult
{
    /// <summary>The capture's primary file path, exactly as handed to the service.</summary>
    public required string PrimaryFilePath { get; init; }

    /// <summary>The file the pixels were read from.</summary>
    public required string AnalyzedSourcePath { get; init; }

    public required AnalyzedSourceKind AnalyzedSourceKind { get; init; }

    public required AnalysisStatus Status { get; init; }

    public required DateTimeOffset AnalyzedAtUtc { get; init; }

    /// <summary>Version of the metric definitions used, see <see cref="ImageQualityMetrics.MetricsVersion"/>.</summary>
    public required string MetricsVersion { get; init; }

    public PhotoMetadata? Metadata { get; init; }

    public ExposureCalculation? Exposure { get; init; }

    public ImageQualityMetrics? Metrics { get; init; }

    /// <summary>One-line, photographer-facing conclusion, e.g. "1/125 s · f/8 · ISO 400 · 50 mm; frame is
    /// essentially black". Never contains a claim that the measurements do not support.</summary>
    public required string Headline { get; init; }

    /// <summary>Compact settings line for the UI, e.g. <c>"1/125 s · f/8 · ISO 400 · 50 mm"</c>. Unknown
    /// fields are omitted, never rendered as zero. Empty when no capture settings were recovered.</summary>
    public required string SettingsSummary { get; init; }

    /// <summary>Ordered summary: measured facts, then inferences, then limitations.</summary>
    public IReadOnlyList<AnalysisStatement> Statements { get; init; } = [];

    public IReadOnlyList<AnalysisDiagnostic> Diagnostics { get; init; } = [];

    /// <summary>Measured facts that deserve attention (18 Nov 2026 UX audit 4.4; empty when there are none or no pixels
    /// were measured). Added in metrics version 1.3.</summary>
    public IReadOnlyList<AnalysisAttention> Attention { get; init; } = [];

    /// <summary>Analysis 1.6: the photographer's summary - exposure, focus, camera shake, tones (and the camera clock
    /// when it is off) - built from the measurements by the service.</summary>
    public IReadOnlyList<AnalysisVerdict> Verdicts { get; init; } = [];

    /// <summary>Audit N-10 / IMP-15 (metrics 2.0): the AF point every surface treats as "the point the camera used" - the
    /// point reported at capture time, else the maker note's recorded point. Null when unknown.</summary>
    public PentaxK200D.Core.Models.AfPoint? UsedAfPoint { get; init; }

    /// <summary>Analysis 1.4: the camera-recorded capture time minus the file's write time, when they differ by more
    /// than an hour (a file saved by this app is written seconds after the shot, so a large offset points at the
    /// camera's clock). Null when unknown or within an hour.</summary>
    public TimeSpan? CameraClockOffset { get; init; }

    /// <summary>Analysis 1.4: how many stops the recorded shutter speed is slower than 1/(35 mm-equivalent focal length),
    /// the usual hand-held limit; null when either value is unknown. Positive = slower than the rule.</summary>
    public double? StopsSlowerThanHandheldRule { get; init; }

    /// <summary>ONNX plan v7 F-1/F-3: the second phase (scene analysis) once it has run - faces, subject mask, their measurements
    /// and verdicts. Null for the first phase's own result, without a scene analyser, and in results stored before it existed. Not
    /// stored with the first phase's entry (it has its own file).</summary>
    public SceneReport? Scene { get; init; }

    /// <summary>Set only for <see cref="AnalysisStatus.Failed"/>. Distinct from any capture error.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Convenience flag for the UI: a result worth rendering numbers from.</summary>
    public bool HasMeasurements => Metrics is not null;
}
