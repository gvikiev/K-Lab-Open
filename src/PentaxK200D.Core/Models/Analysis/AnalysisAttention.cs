namespace PentaxK200D.Core.Models.Analysis;

/// <summary>What a <see cref="AnalysisAttention"/> is about. Only measured facts - never an inference such as
/// "probably camera shake" (18 Nov 2026 UX audit, section 4.4).</summary>
public enum AnalysisAttentionKind
{
    /// <summary>A share of the frame at or above the highlight clipping threshold, at or over the attention limit.</summary>
    HighlightClipping,

    /// <summary>The frame is essentially black (most pixels near black).</summary>
    EssentiallyBlack,

    /// <summary>Analysis 1.4: almost no pixel reaches the edge-gradient threshold in a frame that is not black - no
    /// sharp detail anywhere (the measurement; the cause - defocus, shake, a blank subject - is not claimed).</summary>
    AlmostNoDetail,

    /// <summary>Analysis 1.4: the region around the AF point the camera used is measurably softer than the rest of the
    /// frame (ratio of mean gradients below the limit, at a confidence above None).</summary>
    FocusPointSoft,

    /// <summary>Audit QA-H2 (metrics 1.7): the frame has no usable tonal range (p99.5 - p0.5 below 24 levels) - a
    /// capped lens, far too little exposure, or a deliberately featureless dark frame; the file cannot tell which.</summary>
    NoTonalRange
}

/// <summary>
/// A measured fact about a shot that deserves the photographer's attention (18 Nov 2026 UX audit, section 4.4): it
/// drives the filmstrip's attention mark, the "Attention" strip filter and the optional "pause the sequence" rule.
/// Produced only by the analysis service (the UI never computes a verdict itself); <see cref="Text"/> is a
/// measurement, e.g. "Highlights clipped in 4.2% of the frame".
/// </summary>
public sealed record AnalysisAttention(AnalysisAttentionKind Kind, string Text);
