namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// Overall outcome of one analysis pass. <see cref="Pending"/> exists so the UI can bind a placeholder
/// before the background pass finishes; the rest are terminal.
/// </summary>
public enum AnalysisStatus
{
    Pending,

    /// <summary>Every metric that was applicable ran, and EXIF was read.</summary>
    Complete,

    /// <summary>Something was measured but part of the pipeline was unavailable - e.g. pixels analysed
    /// without EXIF, or RAW metadata read while the embedded preview could not be decoded.</summary>
    Partial,

    /// <summary>The file was readable but nothing could be analysed (unknown container, no decodable
    /// preview). Never an error from the user's point of view - the shot itself is still saved.</summary>
    Unsupported,

    /// <summary>The analysis itself failed (I/O error, corrupt structure). Reported separately from
    /// capture errors so a successful shot never looks like a failed one.</summary>
    Failed,

    /// <summary>Cancelled before completion, typically because a newer capture superseded this one.</summary>
    Cancelled
}

/// <summary>Which file the pixel metrics were actually computed from. Originals are never modified; this
/// only records what was read.</summary>
public enum AnalyzedSourceKind
{
    /// <summary>The capture's own primary file (a plain JPEG capture).</summary>
    PrimaryFile,

    /// <summary>The JPEG companion saved alongside a RAW master (RAW+JPEG capture).</summary>
    CompanionJpeg,

    /// <summary>A JPEG preview embedded inside a TIFF-based RAW container (PEF/DNG).</summary>
    EmbeddedJpegPreview,

    /// <summary>Audit QA-M2 (metrics 1.8): a RAW file (DNG, PEF ...) decoded directly by a Windows RAW codec - the pixels are
    /// the codec's own render (demosaic, white balance, tone curve), neither the camera JPEG nor sensor data.</summary>
    RawCodecRender
}

/// <summary>How much weight a numeric estimate deserves. Deliberately coarse: these are heuristics whose
/// inputs (scene content, camera processing, JPEG compression) are not controlled.</summary>
public enum MetricConfidence
{
    /// <summary>The metric could not be computed, or its preconditions were not met.</summary>
    None,
    Low,
    Medium,
    High
}

/// <summary>Where a metadata value came from, so a reader can tell measured facts from fallbacks.</summary>
public enum MetadataSource
{
    /// <summary>No file yielded any metadata.</summary>
    None,

    /// <summary>Read from the capture's primary file (the RAW master, when there is one).</summary>
    PrimaryFile,

    /// <summary>Read from the file the pixels came from (companion JPEG or embedded preview).</summary>
    AnalyzedSource
}

/// <summary>Classifies a statement in the photographer-facing summary so measured facts are never mixed
/// with guesses about their cause.</summary>
public enum AnalysisStatementKind
{
    /// <summary>Directly measured: an EXIF value, a pixel count, a ratio.</summary>
    Measured,

    /// <summary>An interpretation offered as a hypothesis ("consistent with..."), never as fact.</summary>
    Inferred,

    /// <summary>A limitation of the measurement itself that the reader needs in order to trust it.</summary>
    Limitation
}

/// <summary>How loudly a diagnostic should be surfaced. <see cref="Error"/> is reserved for analysis
/// failures - a damaged or metadata-free file is <see cref="Warning"/> at most, because analysing it is
/// best-effort by design.</summary>
public enum AnalysisDiagnosticSeverity
{
    Info,
    Warning,
    Error
}
