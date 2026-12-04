using PentaxK200D.Core.Models.Analysis;

namespace PentaxK200D.Core.Services;

/// <summary>
/// ONNX plan v7 F-1: the second analysis phase. It runs after the first phase (<see cref="IPhotoAnalysisService"/>) has produced
/// and shown its result, so the photographer never waits for a model to see exposure, focus and overlays. It decodes the same
/// file again, asks an <see cref="ISceneAnalyzer"/> for detections and measures inside them with the first phase's region formulas.
/// <para>
/// Same contract as the first phase: read-only, off the dispatcher, and never throws for a bad file, a missing model, a crashed
/// worker or cancellation - every outcome is a <see cref="SceneReport"/> status. Its errors belong in <c>AnalysisError</c>, never
/// in <c>LastCaptureError</c> or a <c>CaptureResult</c>.
/// </para>
/// </summary>
public interface ISceneAnalysisService
{
    /// <summary>True when a scene analyser with at least one usable model is installed.</summary>
    bool IsConfigured { get; }

    /// <summary>The fingerprint a report produced now would carry; a stored report with another one is stale.</summary>
    string SceneFingerprint { get; }

    /// <summary>Version of the scene formulas in this build.</summary>
    string SceneMetricsVersion { get; }

    SceneProfileInfo ActiveProfile { get; }

    /// <param name="stage1">The first phase's result for the frame (its decode size, orientation, colour space and sharpest
    /// zone are reused).</param>
    Task<SceneReport> AnalyzeAsync(PhotoAnalysisResult stage1, SceneRequest request, CancellationToken cancellationToken = default);
}
