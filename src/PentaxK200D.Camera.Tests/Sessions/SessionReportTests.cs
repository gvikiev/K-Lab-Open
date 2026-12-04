using PentaxK200D.Camera.Sessions;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Tests.Sessions;

/// <summary>FR v1.0 FR-SES-05 (21 Nov 2026): a session report as one self-contained HTML page - no scripts, no links out.</summary>
public sealed class SessionReportTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 21, 22, 0, 0, TimeSpan.FromHours(2));

    [Fact]
    public void The_page_lists_every_shot_with_its_marks_and_escapes_text()
    {
        ReportRow[] rows =
        [
            new("IMGP0001.PEF", At, 4, false, ColorLabel.Red, "1/125 f/8 ISO 100", "Analysed", 14.2),
            new("<b>odd</b>.jpg", At.AddMinutes(1), 0, true, ColorLabel.None, "", "Not analysed", 5.0)
        ];

        var html = SessionReport.Html("Shoot & <Night>", "Notes \"here\"", rows, At);

        Assert.StartsWith("<!DOCTYPE html>", html, StringComparison.Ordinal);
        Assert.Contains("Shoot &amp; &lt;Night&gt;", html, StringComparison.Ordinal);
        Assert.Contains("&lt;b&gt;odd&lt;/b&gt;.jpg", html, StringComparison.Ordinal);
        Assert.Contains("IMGP0001.PEF", html, StringComparison.Ordinal);
        Assert.Contains("★★★★", html, StringComparison.Ordinal);
        Assert.Contains("Red", html, StringComparison.Ordinal);
        Assert.Contains("2 shots", html, StringComparison.Ordinal);
        Assert.Contains("1 reject", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<b>odd", html, StringComparison.Ordinal);
    }
}
