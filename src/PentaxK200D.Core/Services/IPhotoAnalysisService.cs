using PentaxK200D.Core.Models.Analysis;

namespace PentaxK200D.Core.Services;

/// <summary>
/// Reads one already-saved capture and reports what is in the file: EXIF first, then cautious pixel
/// diagnostics. Read-only by contract - implementations must never rewrite, re-save or strip metadata from
/// the original, and must open it for reading with sharing allowed so the UI's own preview decode is not
/// blocked.
/// <para>
/// This service is deliberately outside the camera stack: <c>PentaxK200D.Camera</c> knows nothing about image
/// scoring, and <c>PentaxK200D.Core</c> stays free of WPF/Windows imaging types.
/// </para>
/// </summary>
public interface IPhotoAnalysisService
{
    /// <summary>
    /// Analyses one capture.
    /// <para>
    /// Never throws for a bad file, a corrupt file, an unsupported file, or cancellation: each of those is
    /// reported through <see cref="PhotoAnalysisResult.Status"/> (and <see cref="PhotoAnalysisResult.ErrorMessage"/>
    /// for real failures). That is the contract that lets the capture pipeline start an analysis without any
    /// risk of turning a successful shot into a failure.
    /// </para>
    /// </summary>
    Task<PhotoAnalysisResult> AnalyzeAsync(PhotoAnalysisRequest request, CancellationToken cancellationToken = default);
}
