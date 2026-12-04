namespace PentaxK200D.Core.Models.Analysis;

/// <summary>The question a <see cref="AnalysisVerdict"/> answers.</summary>
public enum AnalysisVerdictTopic
{
    Exposure,
    Focus,
    Shake,
    Tones,
    CameraClock,

    /// <summary>ONNX plan v7 F-3: a scene verdict about a detected face (focus on the eyes, face exposure).</summary>
    Face,

    /// <summary>ONNX plan v7 F-3: a scene verdict about the detected main subject.</summary>
    Subject
}

/// <summary>How a <see cref="AnalysisVerdict"/> reads at a glance.</summary>
public enum AnalysisVerdictLevel
{
    /// <summary>Nothing to change.</summary>
    Good,

    /// <summary>Worth knowing; may or may not need a change.</summary>
    Note,

    /// <summary>A measured problem the next shot should address.</summary>
    Warning,

    /// <summary>Could not be judged from this file.</summary>
    Unknown
}

/// <summary>
/// Analysis 1.6: the photographer's summary of one question ("Is the exposure right?", "Is it sharp at the AF point?",
/// "Is the shutter fast enough hand-held?", "Are the tones within the JPEG?"), built by the analysis service from the
/// measurements - never by the UI. <see cref="Title"/> is the answer; <see cref="Detail"/> gives the measured numbers
/// and, where the cause is a hypothesis, says "consistent with" like every other inference.
/// </summary>
public sealed record AnalysisVerdict(AnalysisVerdictTopic Topic, AnalysisVerdictLevel Level, string Title, string Detail)
{
    /// <summary>"EXPOSURE", "FOCUS", "CAMERA SHAKE", "TONES", "CAMERA CLOCK", "FACE", "SUBJECT".</summary>
    public string TopicLabel => Topic switch
    {
        AnalysisVerdictTopic.Exposure => "EXPOSURE",
        AnalysisVerdictTopic.Focus => "FOCUS",
        AnalysisVerdictTopic.Shake => "CAMERA SHAKE",
        AnalysisVerdictTopic.Tones => "TONES",
        AnalysisVerdictTopic.Face => "FACE",
        AnalysisVerdictTopic.Subject => "SUBJECT",
        _ => "CAMERA CLOCK"
    };
}
