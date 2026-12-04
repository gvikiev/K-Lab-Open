namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// One analysis request. The two paths mirror the capture pipeline exactly: <see cref="PrimaryFilePath"/>
/// is the deliverable the user asked for (the RAW master when shooting RAW+JPEG), while
/// <see cref="CompanionFilePath"/> is the camera-generated JPEG that is cheap and reliable to decode.
/// </summary>
public sealed record PhotoAnalysisRequest
{
    /// <summary>The capture's primary file. Always reported back on the result, and the preferred source
    /// of EXIF when it is a TIFF-based RAW container.</summary>
    public required string PrimaryFilePath { get; init; }

    /// <summary>The JPEG companion written alongside a RAW master, when the capture produced one.</summary>
    public string? CompanionFilePath { get; init; }

    /// <summary>The AF point the camera reported as focused for this shot, when one is actually known - the
    /// caller (<c>CaptureViewModel</c>) is expected to pass <c>null</c> rather than a stale/meaningless value
    /// whenever autofocus wasn't actually requested for this shot (Bulb, manual focus) or the camera reported
    /// Auto/an ambiguous multi-point mask. Used only to anchor <see cref="FocusPointSharpness"/>'s
    /// region; never used to alter EXIF-derived fields.</summary>
    public PentaxK200D.Core.Models.AfPoint? FocusedAfPoint { get; init; }

    /// <summary>Audit QA-M1 (metrics 1.8): when this app saved the file (a capture). The camera-clock check compares the
    /// EXIF time with this; without it only a file written in the last 10 minutes is compared (an older file may have
    /// been copied, so its write time says nothing about the camera's clock).</summary>
    public DateTimeOffset? FileWrittenAtUtc { get; init; }

    /// <summary>Audit N-05 (metrics 2.1): the caller knows no AF point focused this shot (autofocus was not requested, or a
    /// Bulb exposure), so the maker note's recorded "selected" point must not be treated as the point the camera used.</summary>
    public bool AfPointUnavailable { get; init; }

    /// <summary>Contrast/colour/ROI design §5.1 (metrics 2.6): the photographer's subject region (native-frame fractions).
    /// Null: the region of the used AF point is measured instead, or none without one. Part of the in-memory cache key.</summary>
    public RegionOfInterest? Region { get; init; }

    public PhotoAnalysisOptions Options { get; init; } = PhotoAnalysisOptions.Default;
}

/// <summary>
/// Work bounds for one analysis pass. Defaults are deliberately modest: the K200D writes 3872x2592
/// files, and a full Bgra32 decode of one is ~40 MB (measured), which must not be held per thumbnail.
/// </summary>
public sealed record PhotoAnalysisOptions
{
    public static PhotoAnalysisOptions Default { get; } = new();

    /// <summary>Decode width cap. 1600 px keeps a 3:2 frame at ~1.7 MP (~6.8 MB as float luma).</summary>
    public int MaxDecodePixelWidth { get; init; } = 1600;

    /// <summary>Side length of the square tiles used to find flat regions for the noise estimate.</summary>
    public int NoiseTileSize { get; init; } = 32;

    /// <summary>Minimum number of flat tiles required before a noise number is reported at all.</summary>
    public int MinNoiseTiles { get; init; } = 8;

    /// <summary>Turns the (comparatively expensive) frequency-domain directional check on or off.</summary>
    public bool EnableDirectionalBlur { get; init; } = true;

    /// <summary>Side length of the square window fed to the 2-D FFT for the directional check.</summary>
    public int DirectionalWindowSize { get; init; } = 256;

    /// <summary>Turns the focus-point-region sharpness comparison on or off. Its anchor is
    /// <see cref="PhotoAnalysisRequest.FocusedAfPoint"/> or, when that is null, the AF point recorded in the Pentax maker
    /// note (analysis 1.4); with neither - or with <see cref="PhotoAnalysisRequest.AfPointUnavailable"/> - there is
    /// nothing to anchor it to and the comparison is reported as not evaluated.</summary>
    public bool EnableFocusPointSharpness { get; init; } = true;
}
