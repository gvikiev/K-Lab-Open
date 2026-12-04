namespace PentaxK200D.Core.Models.Analysis;

/// <summary>One machine-readable note about the analysis run.</summary>
/// <param name="Severity">How loudly to surface it.</param>
/// <param name="Code">Stable short identifier, so callers can branch on it without parsing prose.</param>
/// <param name="Message">Human-readable explanation.</param>
public sealed record AnalysisDiagnostic(
    AnalysisDiagnosticSeverity Severity,
    string Code,
    string Message);

/// <summary>
/// One sentence of the photographer-facing summary, tagged with what kind of claim it is. Keeping the tag in
/// the model (rather than only in the wording) makes it impossible to render an inference as if it were a
/// measurement without visibly losing the distinction.
/// </summary>
public sealed record AnalysisStatement(AnalysisStatementKind Kind, string Text)
{
    /// <summary>Short label for the UI ("Measured", "Inferred", "Limitation").</summary>
    public string KindLabel => Kind switch
    {
        AnalysisStatementKind.Measured => "Measured",
        AnalysisStatementKind.Inferred => "Inferred",
        _ => "Limitation"
    };
}
