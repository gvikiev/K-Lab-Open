using System.Text.Json.Serialization;

namespace PentaxK200D.Core.Models.Analysis;

/// <summary>ONNX plan v7 §4: one scene pass as the caller asks for it.</summary>
/// <param name="Priority">Interactive for the displayed frame and a Test Shot, Background for strip passes.</param>
/// <param name="Tasks">What to look for.</param>
/// <param name="IsTestShot">A Test Shot: never persisted, faces only by default.</param>
/// <param name="IsCapturePass">The pass of a shot just taken (audit IMP-19): never superseded in the queue.</param>
public sealed record SceneRequest(AnalysisPriority Priority, SceneTasks Tasks, bool IsTestShot = false, bool IsCapturePass = false)
{
    /// <summary>Asked before the pass starts; false drops a queued pass whose frame is no longer shown (ONNX ADR-6). Null = always
    /// wanted. Ignored for <see cref="IsCapturePass"/>.</summary>
    [JsonIgnore]
    public Func<bool>? StillWanted { get; init; }
}

/// <summary>ONNX plan v7 §4: the pixels handed to an <see cref="Services.ISceneAnalyzer"/> - the same bounded Bgra32 decode the
/// first phase measured.</summary>
/// <param name="Bgra">Bgra32 rows, <paramref name="Stride"/> bytes apart.</param>
/// <param name="ExifOrientation">The file's EXIF orientation (1-8; 0 = unknown), for turning the model input upright.</param>
/// <param name="AppliedOrientation">The orientation already applied to these pixels (0/1 = native sensor frame; 5-8 = a portrait
/// decode that is already upright, see PixelFrame in the analysis project). Results always come back in native-frame fractions.</param>
public sealed record SceneFrame(
    ReadOnlyMemory<byte> Bgra, int Width, int Height, int Stride, int ExifOrientation, int AppliedOrientation, AnalysisPriority Priority);

/// <summary>A point in fractions (0-1) of the camera's native sensor frame, like <see cref="RegionOfInterest"/>.</summary>
public readonly record struct NativePoint(double X, double Y);

/// <summary>
/// ONNX plan v7 F-4: one thing a model found. The box reuses <see cref="RegionOfInterest"/> (native-frame fractions, its
/// validation and <see cref="RegionGeometry"/>), so a detection can become the photographer's subject region with one click
/// (stored then as <see cref="RegionSource.User"/>). <see cref="Metrics"/> are the first phase's region formulas measured inside
/// the box (stage 1.5).
/// </summary>
public sealed record DetectedRegion(
    DetectedRegionKind Kind,
    RegionOfInterest Box,
    float Confidence,
    string? Label = null,
    IReadOnlyList<NativePoint>? Landmarks = null,
    RegionMetrics? Metrics = null,
    FaceMesh? Mesh = null,
    PortraitParts? Parts = null,
    BodyPose? Pose = null);

/// <summary>
/// ONNX ADR-4 / plan v7 §4: a mask as run lengths over a <see cref="Width"/> x <see cref="Height"/> grid in the native frame,
/// row-major, alternating off/on and starting with an "off" run (which may be 0). Cropped to the image (no letterbox padding).
/// Compact like the <see cref="FocusMap"/> bit masks, so a stored scene report stays small.
/// </summary>
/// <param name="Saliency">ONNX O4: optional - the model's continuous map on the same grid (row-major, <see cref="Width"/> x
/// <see cref="Height"/> bytes), 0-255 = the min-max normalised value x 255 sampled at the same input point as each mask cell (so a cell is
/// inside where its normalised value reached <see cref="Threshold"/>/255). Null for masks without a map and for scenes stored before O4;
/// an additive field (a base64 string in JSON, omitted when null), so neither the worker protocol nor the model fingerprint changes.</param>
public sealed record DetectedMask(
    DetectedRegionKind Kind, int Width, int Height, int[] RunLengths, byte Threshold, float Confidence, byte[]? Saliency = null)
{
    /// <summary>Run-length encodes <paramref name="cells"/> (row-major, true = inside).</summary>
    public static DetectedMask Encode(
        DetectedRegionKind kind, int width, int height, ReadOnlySpan<bool> cells, byte threshold, float confidence)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (cells.Length != width * height)
        {
            throw new ArgumentException($"Expected {width * height} cells, got {cells.Length}.", nameof(cells));
        }

        var runs = new List<int>();
        var current = false;
        var length = 0;
        foreach (var cell in cells)
        {
            if (cell == current)
            {
                length++;
                continue;
            }

            runs.Add(length);
            current = cell;
            length = 1;
        }

        runs.Add(length);
        return new DetectedMask(kind, width, height, [.. runs], threshold, confidence);
    }

    /// <summary>The cells back; throws <see cref="InvalidDataException"/> when the runs do not cover the grid exactly.</summary>
    public bool[] Decode()
    {
        var cells = new bool[Width * Height];
        var index = 0;
        var on = false;
        foreach (var run in RunLengths)
        {
            if (run < 0 || index + run > cells.Length)
            {
                throw new InvalidDataException("The mask's run lengths do not fit its grid.");
            }

            if (on)
            {
                Array.Fill(cells, true, index, run);
            }

            index += run;
            on = !on;
        }

        return index == cells.Length ? cells : throw new InvalidDataException("The mask's run lengths do not cover its grid.");
    }

    /// <summary>Share of the grid inside the mask, 0-1; 0 for runs that do not fit.</summary>
    [JsonIgnore]
    public double Coverage
    {
        get
        {
            long inside = 0;
            long total = 0;
            for (var i = 0; i < RunLengths.Length; i++)
            {
                total += RunLengths[i];
                if (i % 2 == 1)
                {
                    inside += RunLengths[i];
                }
            }

            return total == (long)Width * Height && total > 0 ? (double)inside / total : 0;
        }
    }
}

/// <summary>Which pixels a face's sharpness was measured on (ONNX ADR-10).</summary>
public enum FaceMeasurementSource
{
    /// <summary>A crop of the full-resolution file - the eyes keep their real detail.</summary>
    FullResolutionCrop,

    /// <summary>The bounded analysis decode (embedded RAW preview, or the file could not be cropped): small eyes may not be
    /// measurable, and the ratio partly measures resampling.</summary>
    AnalysisDecode
}

/// <summary>
/// ONNX plan v7 T3.4: what was measured for one detected face - facts, not verdicts. Sharpness values are the first phase's
/// 90th-percentile gradient (the AF-region statistic) inside each eye box and inside the face's sharpest eye-sized patch, all on the
/// same pixels at the same scale, so <see cref="EyeToFaceSharpness"/> compares like with like. Null where a value could not be measured (eye box too small,
/// eye outside the frame), with <see cref="Note"/> saying why.
/// </summary>
public sealed record FaceMeasurement
{
    /// <summary>The face box (native-frame fractions), as the detector reported it.</summary>
    public required RegionOfInterest Face { get; init; }

    public RegionOfInterest? LeftEye { get; init; }

    public RegionOfInterest? RightEye { get; init; }

    /// <summary>The sharpest eye-sized patch inside the face box (not the whole face's percentile: a small sharp nose would hardly
    /// move that).</summary>
    public double? FaceSharpness { get; init; }

    public double? LeftEyeSharpness { get; init; }

    public double? RightEyeSharpness { get; init; }

    /// <summary>The sharper eye's sharpness divided by <see cref="FaceSharpness"/>: ≈ 1 when the eyes carry the face's finest detail,
    /// well below 1 when another part of the face (nose, ear, hair) is sharper - focus that missed the eyes.</summary>
    public double? EyeToFaceSharpness { get; init; }

    /// <summary>Mean luma of the face (0-255) on the analysis decode.</summary>
    public double? FaceMeanLuma { get; init; }

    /// <summary>The face's linear brightness relative to the whole frame's, in EV (negative = darker than the frame; sRGB
    /// approximation of the decoded bytes).</summary>
    public double? FaceVsFrameEv { get; init; }

    /// <summary>Head turn from the landmarks: the nose's offset from the midpoint between the eyes along the eye line, in units of the
    /// eye distance (≈ 0 frontal; sign = towards the subject's left or right). Coarse, for composition advice only.</summary>
    public double? HeadYaw { get; init; }

    /// <summary>Eye distance in pixels of the measured image - small faces give low confidence.</summary>
    public double? EyeDistancePixels { get; init; }

    /// <summary>Scene metrics 1.5: the light across the face - the subject's right cheek against the left cheek, in EV (median luma of a
    /// patch below each eye, linear light; negative = the right cheek darker). Null without mouth landmarks, with the head turned far
    /// (a cheek may leave the face), or with a cheek at white.</summary>
    public double? CheekContrastEv { get; init; }

    /// <summary>Scene metrics 1.6: share of the face box at white (all three channels at 250 or more) - a blown face, not bright skin
    /// whose red channel alone is at its limit. Null when the face could not be cut out.</summary>
    public double? FaceWhiteClippedRatio { get; init; }

    /// <summary>Scene metrics 1.5: how many eyes show a catchlight - a small bright point in the iris area (0-2). Null when the eyes are
    /// too small for it (eye distance under <c>FaceMeasurer.MinimumCatchlightEyeDistance</c>). Reflections in glasses count too.</summary>
    public int? Catchlights { get; init; }

    /// <summary>Scene metrics 1.8, from the face mesh: the more closed of the two eyes, 0 open - 1 shut (blendshape score, not a
    /// measured gap). Null without the expression model.</summary>
    public double? EyeBlink { get; init; }

    /// <summary>Scene metrics 1.8: the smile score, mean of both mouth corners, 0-1.</summary>
    public double? Smile { get; init; }

    /// <summary>Scene metrics 1.8: the open-jaw score, 0-1.</summary>
    public double? MouthOpen { get; init; }

    /// <summary>Scene metrics 1.8: the eye line in the native frame, degrees from the +x axis towards +y (subject's right eye to left
    /// eye, in pixels). The picture's upright roll follows from it and the EXIF orientation.</summary>
    public double? EyeLineDegrees { get; init; }

    /// <summary>Scene metrics 1.8: the eye sockets (under the brows) against the cheeks in EV; negative = the eyes sit in shadow.</summary>
    public double? EyeSocketVsCheekEv { get; init; }

    /// <summary>Scene metrics 1.8: the forehead against the cheeks in EV; positive = light from above.</summary>
    public double? ForeheadVsCheekEv { get; init; }

    /// <summary>Scene metrics 1.12: how much brighter the skin turned to the picture's right is than the skin turned to the left, in
    /// EV (negative = lit from the left), read from the face's shape.</summary>
    public double? LightSideEv { get; init; }

    /// <summary>Scene metrics 1.12: the same for skin turned up against skin turned down; positive = lit from above.</summary>
    public double? LightTopEv { get; init; }

    /// <summary>Scene metrics 1.12: how sharply the brightness of the skin changes - the 90th percentile gradient of the smoothed skin,
    /// in stops per eye distance. Soft light a few, hard light with sharp shadow edges many times more.</summary>
    public double? LightHardness { get; init; }

    /// <summary>Scene metrics 1.9, from the portrait parts: face skin above the mouth against the whole frame, in EV.</summary>
    public double? SkinVsFrameEv { get; init; }

    /// <summary>Scene metrics 1.9: share of that skin at white (all three channels).</summary>
    public double? SkinWhiteShare { get; init; }

    /// <summary>Scene metrics 1.9: the median CIELAB a* and b* of that skin - its colour, not a cast: skin differs between people.</summary>
    public double? SkinA { get; init; }

    public double? SkinB { get; init; }

    /// <summary>Scene metrics 1.9: hair against the background right around it, in EV.</summary>
    public double? HairVsBackgroundEv { get; init; }

    /// <summary>Scene metrics 1.9: the person (skin, hair, clothes) against the background of the square, in EV.</summary>
    public double? PersonVsBackgroundEv { get; init; }

    public FaceMeasurementSource Source { get; init; }

    public MetricConfidence Confidence { get; init; }

    public string? Note { get; init; }
}

/// <summary>
/// ONNX plan v7 T4.3: what was measured for the main subject a saliency mask outlined - facts, not verdicts. Sharpness is the first
/// phase's 90th-percentile gradient over the subject's and the background's pixels, leaving out a band along the mask's edge (the
/// outline itself is an edge on both sides). On the analysis decode, in the decode's own pixels.
/// </summary>
public sealed record SubjectMeasurement
{
    /// <summary>Share of the frame inside the mask, 0-1.</summary>
    public double Coverage { get; init; }

    public double? SubjectSharpness { get; init; }

    public double? BackgroundSharpness { get; init; }

    /// <summary>RF-C3 (RF-C3): share of the background's pixels (outside the mask and its outline band) whose gradient reaches
    /// the first phase's "no detail" floor - how busy the background is. Null when there is no background, and in scenes measured before RF-C3 (the scene version did not change).</summary>
    public double? BackgroundEdgeDensity { get; init; }

    /// <summary>Subject sharpness over background sharpness: well above 1 for a sharp subject on a soft background (shallow depth
    /// of field); near 1 when both are equally sharp or equally soft (deep focus - or the whole frame blurred).</summary>
    public double? SubjectToBackgroundSharpness { get; init; }

    public double? SubjectMeanLuma { get; init; }

    public double? BackgroundMeanLuma { get; init; }

    /// <summary>Subject's linear brightness against the background's, in EV (sRGB approximation of the decoded bytes).</summary>
    public double? SubjectVsBackgroundEv { get; init; }

    /// <summary>Share of the subject's pixels with any colour channel at its limit (≥ 250): blown to white, or a strong colour clipped -
    /// a bright orange pumpkin has its red channel there without being white.</summary>
    public double? SubjectHighlightClippedRatio { get; init; }

    /// <summary>Scene metrics 1.4: share of the subject's pixels with all three channels at the limit (≥ 250) - blown to white, no detail
    /// or colour left. Null in reports from before 1.4.</summary>
    public double? SubjectWhiteClippedRatio { get; init; }

    public int SubjectPixels { get; init; }

    public int BackgroundPixels { get; init; }

    public MetricConfidence Confidence { get; init; }

    public string? Note { get; init; }
}

/// <summary>Vision features stage 3: a depth model's relative depth over a <see cref="Width"/> x <see cref="Height"/> grid in the
/// native frame, row-major; <see cref="Near"/> is 0 (farthest in this picture) - 255 (nearest). Relative only: no distances.</summary>
public sealed record DepthMap(int Width, int Height, byte[] Near)
{
    [JsonIgnore]
    public bool IsUsable => Width > 0 && Height > 0 && Near is not null && Near.Length == (long)Width * Height;
}

/// <summary>Vision features stage 3: facts from the depth map. Values are shares of the picture's own near-far range, not metres.</summary>
public sealed record DepthMeasurement
{
    /// <summary>How much nearer the main subject is than the rest (median against median), -1 to 1; null without a subject mask.</summary>
    public double? Separation { get; init; }

    /// <summary>Share of the picture in the nearest third of its depth range.</summary>
    public double NearShare { get; init; }

    /// <summary>Share of the picture's border band that is nearer than the main subject (something in front intrudes from an edge);
    /// null without a subject mask.</summary>
    public double? NearEdgeShare { get; init; }

    public MetricConfidence Confidence { get; init; }
}

/// <summary>What an <see cref="Services.ISceneAnalyzer"/> returns for one frame: detections only, no measurements.</summary>
public sealed record SceneDetections(
    SceneStageStatus Status,
    SceneSkipReason? SkipReason,
    IReadOnlyList<DetectedRegion> Regions,
    IReadOnlyList<DetectedMask> Masks,
    IReadOnlyList<string> ActiveModels,
    IReadOnlyList<string> QuarantinedModels,
    TimeSpan InferenceDuration)
{
    /// <summary>Vision features stage 3: the depth map, when a depth model ran.</summary>
    public DepthMap? Depth { get; init; }

    public static SceneDetections Skipped(SceneSkipReason reason) =>
        new(SceneStageStatus.Skipped, reason, [], [], [], [], TimeSpan.Zero);

    public static SceneDetections NotConfigured { get; } =
        new(SceneStageStatus.NotConfigured, SceneSkipReason.NoModelsConfigured, [], [], [], [], TimeSpan.Zero);
}

/// <summary>ONNX ADR-12: the active machine profile and, when it limits anything, why (for Settings → Local AI analysis).</summary>
public sealed record SceneProfileInfo(SceneProfileLevel Level, string? Reason = null)
{
    public static SceneProfileInfo Off(string reason) => new(SceneProfileLevel.Off, reason);
}

/// <summary>Self-test of the installed models (Settings → "Re-check").</summary>
public sealed record SceneSelfTestResult(bool Ok, IReadOnlyList<string> Messages);

/// <summary>
/// ONNX plan v7 F-3: the second phase's result for one frame, attached to <see cref="PhotoAnalysisResult.Scene"/>. Versioned on its
/// own (<see cref="SceneMetricsVersion"/>, <see cref="SceneFingerprint"/>) and stored beside the first phase's entry, so a model
/// change never invalidates the first phase's measurements.
/// </summary>
public sealed record SceneReport
{
    public required SceneStageStatus Status { get; init; }

    public SceneSkipReason? SkipReason { get; init; }

    /// <summary>Version of the scene formulas (stage 1.5 and scene verdicts).</summary>
    public required string SceneMetricsVersion { get; init; }

    /// <summary>Which models produced this (ids, versions, hashes, runtime major.minor); empty when none ran.</summary>
    public required string SceneFingerprint { get; init; }

    public IReadOnlyList<DetectedRegion> Regions { get; init; } = [];

    /// <summary>ONNX plan v7 M7: the tasks this pass was asked for (objects and text are asked on demand or in a product shoot);
    /// None in reports from before - read as "faces and subject".</summary>
    public SceneTasks Tasks { get; init; }

    public IReadOnlyList<DetectedMask> Masks { get; init; } = [];

    /// <summary>ONNX plan v7 T3.4: per detected face, its and its eyes' measurements (same order as the face regions).</summary>
    public IReadOnlyList<FaceMeasurement> Faces { get; init; } = [];

    /// <summary>ONNX plan v7 T4.3: the main subject's measurements, when a subject mask was found.</summary>
    public SubjectMeasurement? Subject { get; init; }

    /// <summary>Vision features stage 3: what the depth map says; the map itself is not stored.</summary>
    public DepthMeasurement? Depth { get; init; }

    /// <summary>Vision features stage 4: the pose of the person with the main face.</summary>
    public PoseMeasurement? Pose { get; init; }

    public IReadOnlyList<AnalysisVerdict> Verdicts { get; init; } = [];

    /// <summary>Limits of this pass the reader should know (decode size differs from the first phase, a model was skipped, ...).</summary>
    public IReadOnlyList<string> Caveats { get; init; } = [];

    public IReadOnlyList<string> ActiveModels { get; init; } = [];

    public IReadOnlyList<string> QuarantinedModels { get; init; } = [];

    /// <summary>Set only for <see cref="SceneStageStatus.Failed"/>: the error type and message, no file paths.</summary>
    public string? ErrorMessage { get; init; }

    public TimeSpan Duration { get; init; }

    /// <summary>A pass whose detections are worth showing and storing.</summary>
    [JsonIgnore]
    public bool HasDetections => Status is SceneStageStatus.Completed or SceneStageStatus.Partial;
}
