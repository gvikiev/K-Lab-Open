using PentaxK200D.Core.Models.Analysis;

namespace PentaxK200D.Core.Services;

/// <summary>
/// ONNX plan v7 §4 (ADR-3, ADR-5): finds things in a decoded frame - faces, a subject mask, objects, text - and returns them in
/// native-frame fractions. Pixel level, no file access. The implementation runs the models out of process (the ONNX worker); Core
/// only knows this neutral contract.
/// <para>
/// Never throws for a model, worker or runtime failure or for cancellation: each becomes a <see cref="SceneDetections"/> status.
/// </para>
/// </summary>
public interface ISceneAnalyzer
{
    /// <summary>False when no usable model is installed; <see cref="DetectAsync"/> then returns <see cref="SceneStageStatus.NotConfigured"/>.</summary>
    bool IsConfigured { get; }

    /// <summary>Identifies the active models (ids, versions, hashes) and the runtime's major.minor; part of the stored scene key.</summary>
    string ModelFingerprint { get; }

    /// <summary>ONNX audit O1: the fingerprint of a scene whose report names <paramref name="activeModels"/> as the models that ran.
    /// Equal to <see cref="ModelFingerprint"/> when they are the selected ones; different when a model stood in at run time for a
    /// selected one that failed to load, so such a scene is never stored or kept as current.</summary>
    string FingerprintFor(IReadOnlyList<string> activeModels) => ModelFingerprint;

    /// <summary>Diagnostics only (execution provider, CPU class) - never part of a key (ONNX ADR-12 item 7).</summary>
    string RuntimeFingerprint { get; }

    SceneProfileInfo ActiveProfile { get; }

    Task<SceneDetections> DetectAsync(SceneFrame frame, SceneTasks tasks, CancellationToken cancellationToken = default);

    Task<SceneSelfTestResult> VerifyAsync(CancellationToken cancellationToken = default);

    bool TryClearQuarantine(string modelId);
}
