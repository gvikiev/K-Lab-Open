namespace PentaxK200D.Camera.Workflow;

/// <summary>
/// Audit IMP-3 (18 Nov 2026, second photo-quality audit): the scratch files of a disposable Test Shot. A RAW+JPEG test shot
/// writes two files - the RAW master and the JPEG companion - and both live only until the preview is decoded and the
/// analysis has read them. Pure so the rule is tested; the view model does the deleting.
/// </summary>
public static class TestShotScratch
{
    /// <summary>The files to delete once a disposable Test Shot is done with: none when it is kept (the _test subfolder).</summary>
    public static IReadOnlyList<string> PathsToDelete(string? filePath, string? companionFilePath, bool keep)
    {
        if (keep)
        {
            return [];
        }

        return new[] { filePath, companionFilePath }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
