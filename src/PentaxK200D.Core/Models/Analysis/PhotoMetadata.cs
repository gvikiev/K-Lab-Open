namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// Capture metadata as recorded in the file, typed. Every field is nullable on purpose: absent, invalid or
/// contradictory metadata is represented as <c>null</c> (unknown), never as zero, and never inferred from
/// the image pixels. Nothing here is derived from brightness - see <see cref="ExposureCalculation"/> for
/// the only values that are computed, and which are computed from EXIF alone.
/// </summary>
public sealed record PhotoMetadata
{
    public string? Make { get; init; }

    public string? Model { get; init; }

    public string? Software { get; init; }

    /// <summary>Camera body serial number - only when the file actually records one. The K200D JPEGs
    /// checked while implementing this do not, so this stays null for them. Never logged.</summary>
    public string? SerialNumber { get; init; }

    /// <summary>Original capture time as recorded, converted to UTC using the file's own local time and
    /// this machine's time zone rules. Null when the tag is missing or unparseable.</summary>
    public DateTimeOffset? CapturedAtUtc { get; init; }

    /// <summary>Shutter speed in seconds (EXIF ExposureTime).</summary>
    public double? ExposureSeconds { get; init; }

    /// <summary>Working f-number (EXIF FNumber). Not the APEX ApertureValue - see <see cref="ExposureCalculation"/>.</summary>
    public double? FNumber { get; init; }

    /// <summary>ISO speed as recorded by the camera. EXIF only - never estimated from noise.</summary>
    public int? Iso { get; init; }

    /// <summary>Focal length in millimetres.</summary>
    public double? FocalLengthMm { get; init; }

    /// <summary>The camera's own 35 mm equivalent focal length, when it records one. Not computed from a
    /// crop factor by this app.</summary>
    public double? FocalLength35mmEquivalent { get; init; }

    /// <summary>EXIF exposure program as the camera labels it (e.g. "Manual control"), when present.</summary>
    public string? ExposureProgram { get; init; }

    /// <summary>EXIF metering mode as the camera labels it (e.g. "Multi-segment").</summary>
    public string? MeteringMode { get; init; }

    /// <summary>Whether the flash fired. Null when the tag is missing or the value is not a plain
    /// fired/did-not-fire answer (the EXIF flash tag is a bitfield that also encodes modes).</summary>
    public bool? FlashFired { get; init; }

    /// <summary>Subject distance in metres, only when the camera wrote a usable value. The K200D writes a
    /// range ("Close view") instead, so this is usually null while
    /// <see cref="SubjectDistanceRange"/> carries the camera's own wording.</summary>
    public double? SubjectDistanceMetres { get; init; }

    public string? SubjectDistanceRange { get; init; }

    /// <summary>Audit N-15 (metrics 2.2): "sRGB", "Adobe RGB" (EXIF ColorSpace uncalibrated + InteropIndex R03) or
    /// "Uncalibrated"; null when the file does not say.</summary>
    public string? ColorSpace { get; init; }

    /// <summary>EXIF ExposureBiasValue (exposure compensation) in EV, or null when absent.</summary>
    public double? ExposureBiasEv { get; init; }

    /// <summary>Analysis 1.4: the AF point the camera recorded as selected (Pentax maker note tag 0x000E) when it names
    /// one point - "Select" or fixed-centre AF. Null for automatic point selection, where the K200D does not record
    /// which point achieved focus. ⚠ Verified on two K200D files only (both Center).</summary>
    public AfPoint? RecordedAfPoint { get; init; }

    /// <summary>The maker note's AF point selection in words ("Center", "Auto - the focused point is not recorded").</summary>
    public string? AfPointSelection { get; init; }

    /// <summary>Contrast/colour/ROI plan 2 (metrics 2.5): the white-balance preset this frame was shot with - Pentax maker
    /// note 0x0019 first, else EXIF WhiteBalance 0 = Auto (EXIF 1 means "not auto", so it stays unknown). Null when unknown.
    /// ⚠ Hardware-unverified: the maker-note values follow ExifTool and are not checked on a K200D.</summary>
    public PentaxK200D.Core.Models.WhiteBalanceMode? WhiteBalanceUsed { get; init; }

    /// <summary>Raw EXIF orientation (1-8), or null when absent. WPF/WIC does not apply this when decoding,
    /// so directional results are rotated by it before being reported.</summary>
    public int? Orientation { get; init; }

    /// <summary>Which file these values came from.</summary>
    public required MetadataSource Source { get; init; }

    /// <summary>
    /// Per-field provenance, keyed by the name of the <see cref="PhotoMetadata"/> property. Only fields that
    /// were actually filled appear. Useful when RAW and companion EXIF disagree, and to keep it visible that
    /// a value is a camera record rather than something this app worked out.
    /// </summary>
    public IReadOnlyDictionary<string, MetadataSource> FieldSources { get; init; } =
        new Dictionary<string, MetadataSource>();

    /// <summary>Human-readable notes about anything odd found while reading: conflicting duplicates,
    /// values that failed validation, directories that were ignored.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>True when at least one camera setting was recovered. A file can carry a make/model and
    /// nothing else, which is not enough to describe the exposure.</summary>
    public bool HasCaptureSettings =>
        ExposureSeconds is not null || FNumber is not null || Iso is not null || FocalLengthMm is not null;
}
