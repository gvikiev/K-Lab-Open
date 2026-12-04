namespace PentaxK200D.Core.Models.Analysis;

/// <summary>Why no no-reference quality score is being shown.</summary>
public enum NoReferenceQualityStatus
{
    /// <summary>No model is bundled. This is the deliberate default - see the reason text.</summary>
    NotConfigured
}

/// <summary>
/// Placeholder for a no-reference image-quality model score.
/// <para>
/// A score is only meaningful if a real, licensed model can be redistributed and run locally, with its
/// provenance and preprocessing documented. None is bundled: shipping an ONNX NRIQA model raises licence and
/// provenance questions that cannot be answered by guessing, and an unexplained "quality 6.4/10" would be
/// exactly the kind of false precision this feature avoids. The status is therefore
/// <see cref="NoReferenceQualityStatus.NotConfigured"/> and there is no number.
/// </para>
/// </summary>
public sealed record NoReferenceQualityResult
{
    public required NoReferenceQualityStatus Status { get; init; }

    public required string Reason { get; init; }
}
