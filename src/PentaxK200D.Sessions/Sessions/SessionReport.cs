using System.Globalization;
using System.Net;
using System.Text;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Sessions;

/// <summary>One shot in a session report (the same columns as the CSV shot list).</summary>
public sealed record ReportRow(
    string FileName, DateTimeOffset CapturedAt, int Rating, bool Rejected, ColorLabel Label, string Settings, string Analysis, double SizeMegabytes);

/// <summary>
/// FR v1.0 FR-SES-05 (21 Nov 2026): a session report as one self-contained HTML page - for a client, a lab or the archive. Plain
/// HTML and inline CSS only: no scripts, no fonts or images fetched from anywhere, every text HTML-encoded. No photos are
/// embedded; the file names refer to the session folder.
/// </summary>
public static class SessionReport
{
    public static string Html(string sessionName, string? notes, IReadOnlyList<ReportRow> rows, DateTimeOffset generatedAt)
    {
        ArgumentNullException.ThrowIfNull(rows);
        static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
        var inv = CultureInfo.InvariantCulture;
        var rejects = rows.Count(r => r.Rejected);
        var rated = rows.Count(r => r.Rating > 0);

        var html = new StringBuilder();
        html.AppendLine("<!DOCTYPE html>");
        html.AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\">");
        html.Append("<title>").Append(E(sessionName)).AppendLine(" - shots</title>");
        html.AppendLine("<style>body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#222}h1{font-size:20px;margin:0 0 4px}"
                        + ".meta{color:#666;font-size:12px;margin-bottom:16px}table{border-collapse:collapse;font-size:12px;width:100%}"
                        + "th,td{border-bottom:1px solid #ddd;padding:4px 8px;text-align:left}th{background:#f3f3f3}"
                        + "tr.reject td{color:#999;text-decoration:line-through}.num{text-align:right}</style>");
        html.AppendLine("</head><body>");
        html.Append("<h1>").Append(E(sessionName)).AppendLine("</h1>");
        html.Append("<div class=\"meta\">")
            .Append(E(string.Create(inv, $"{rows.Count} shots · {rated} rated · {rejects} reject{(rejects == 1 ? string.Empty : "s")} · report of {generatedAt:yyyy-MM-dd HH:mm}")))
            .AppendLine("</div>");
        if (!string.IsNullOrWhiteSpace(notes))
        {
            html.Append("<p>").Append(E(notes)).AppendLine("</p>");
        }

        html.AppendLine("<table><thead><tr><th>File</th><th>Captured</th><th>Rating</th><th>Label</th><th>Reject</th>"
                        + "<th>Recorded settings</th><th>Analysis</th><th class=\"num\">Size, MB</th></tr></thead><tbody>");
        foreach (var r in rows)
        {
            html.Append(r.Rejected ? "<tr class=\"reject\">" : "<tr>")
                .Append("<td>").Append(E(r.FileName)).Append("</td>")
                .Append("<td>").Append(E(r.CapturedAt.ToString("yyyy-MM-dd HH:mm:ss", inv))).Append("</td>")
                .Append("<td>").Append(r.Rating > 0 ? new string('★', Math.Clamp(r.Rating, 0, FrameMark.MaxRating)) : string.Empty).Append("</td>")
                .Append("<td>").Append(r.Label == ColorLabel.None ? string.Empty : E(r.Label.ToString())).Append("</td>")
                .Append("<td>").Append(r.Rejected ? "yes" : string.Empty).Append("</td>")
                .Append("<td>").Append(E(r.Settings)).Append("</td>")
                .Append("<td>").Append(E(r.Analysis)).Append("</td>")
                .Append("<td class=\"num\">").Append(r.SizeMegabytes.ToString("0.0", inv)).Append("</td>")
                .AppendLine("</tr>");
        }

        html.AppendLine("</tbody></table></body></html>");
        return html.ToString();
    }
}
