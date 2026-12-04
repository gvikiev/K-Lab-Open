namespace PentaxK200D.Core.Models.Analysis;

/// <summary>ONNX plan v7 F-1 (docs/onnx-final-implementation-plan.md §4): what the second analysis phase (scene analysis) is asked
/// to look for. Model-neutral names: Core never names a runtime (ONNX ADR-3).</summary>
[Flags]
public enum SceneTasks
{
    None = 0,

    /// <summary>Faces with their landmarks (eyes, nose, mouth corners).</summary>
    Faces = 1,

    /// <summary>A mask of the main subject.</summary>
    SubjectMask = 2,

    /// <summary>Labelled object boxes.</summary>
    Objects = 4,

    /// <summary>Text boxes (labels in product shots).</summary>
    Text = 8,

    /// <summary>Release audit 27.11.2026 B4: the vision helpers on the faces - face mesh, expression, portrait parts and body pose.
    /// Standard/Performance kept frames only; never on Light (Minimal) or a Test Shot. Asked together with <see cref="Faces"/>.</summary>
    FaceDetails = 16
}

/// <summary>ONNX ADR-6: who waits for a scene pass. The displayed frame and a Test Shot are <see cref="Interactive"/>; a strip or
/// "Analyse all" pass is <see cref="Background"/>.</summary>
public enum AnalysisPriority
{
    Interactive,
    Background
}

/// <summary>How a scene pass ended. Every outcome is an ordinary result, never an exception (AGENTS.md: analysis never breaks a
/// capture).</summary>
public enum SceneStageStatus
{
    /// <summary>No scene analyser is installed or no model is usable; the first phase stands alone.</summary>
    NotConfigured,

    Completed,

    /// <summary>Some requested tasks ran, others were skipped (for example a quarantined model).</summary>
    Partial,

    /// <summary>Nothing ran; <see cref="SceneReport.SkipReason"/> says why.</summary>
    Skipped,

    /// <summary>The pass stopped unexpectedly; the first phase's result is unaffected.</summary>
    Failed
}

/// <summary>Why a scene pass (or part of it) did not run.</summary>
public enum SceneSkipReason
{
    DisabledByUser,
    NoModelsConfigured,
    IntegrityCheckFailed,
    LicenseBlocked,
    Quarantined,

    /// <summary>A background pass was dropped because the queue was full; not final - it is retried when the frame is shown.</summary>
    QueueBackpressureSkipped,

    Cancelled,

    /// <summary>The frame it was queued for is no longer wanted (the photographer moved on before it started).</summary>
    Superseded,

    WorkerUnavailable,

    /// <summary>The machine profile is Off (too little memory, the runtime could not load).</summary>
    ProfileOff,

    /// <summary>The first phase measured no pixels, so there is nothing to look at.</summary>
    NoPixels
}

/// <summary>What a <see cref="DetectedRegion"/> or <see cref="DetectedMask"/> outlines.</summary>
public enum DetectedRegionKind
{
    Face,
    LeftEye,
    RightEye,
    Subject,
    Object,
    Text
}

/// <summary>ONNX ADR-12: the machine class the scene analysis adapts to.</summary>
public enum SceneProfileLevel
{
    Off,
    Minimal,
    Standard,
    Performance
}
