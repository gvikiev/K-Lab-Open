using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Sessions;

/// <summary>One shot as the session journal records it (FR v1.0 FR-SES-02). <see cref="Kind"/> is "kept", "test" or
/// "import"; the requested values are what the app sent with the shot (null = the body's own setting).</summary>
public sealed record ShotRecord
{
    public required DateTimeOffset At { get; init; }
    public required string Kind { get; init; }
    public required bool Saved { get; init; }
    public string? FilePath { get; init; }
    public string? CompanionFilePath { get; init; }
    public string? Error { get; init; }
    public CaptureFileFormat? Format { get; init; }
    public string? ShutterSpeed { get; init; }
    public string? Aperture { get; init; }
    public string? Iso { get; init; }
    public double? BulbSeconds { get; init; }
    public CaptureTimings? Timings { get; init; }
    public int? SequenceFrame { get; init; }
}

/// <summary>
/// FR v1.0 FR-SES-02 (21 Nov 2026): the session's shot journal, <c>.k200d\shots.jsonl</c> - one JSON object per line, appended,
/// never rewritten. It keeps what the files cannot: shots that failed and why, what was requested, how long each stage took.
/// The photos stay the source of truth for what exists (photo-sessions design §4); this is a history beside them. Paths are
/// relative to the session folder; no EXIF, no serial numbers. Never throws - a journal that cannot be written must not
/// affect a shot.
/// </summary>
public static class ShotJournal
{
    public const string FileName = "shots.jsonl";

    private static readonly object Gate = new();

    public static bool Append(string sessionFolder, ShotRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        try
        {
            var cache = new DirectoryInfo(Path.Combine(sessionFolder, SessionFolderLayout.CacheFolderName));
            if (!cache.Exists)
            {
                cache.Create();
                cache.Attributes |= FileAttributes.Hidden;
            }

            var line = ToJson(sessionFolder, record) + "\n";
            lock (Gate)
            {
                File.AppendAllText(Path.Combine(cache.FullName, FileName), line, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static string ToJson(string sessionFolder, ShotRecord r)
    {
        var node = new JsonObject
        {
            ["at"] = r.At.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            ["kind"] = r.Kind,
            ["saved"] = r.Saved
        };

        void Add(string name, JsonNode? value)
        {
            if (value is not null)
            {
                node[name] = value;
            }
        }

        Add("file", Relative(sessionFolder, r.FilePath));
        Add("companion", Relative(sessionFolder, r.CompanionFilePath));
        Add("error", r.Error);
        Add("format", r.Format?.ToString());
        Add("shutter", r.ShutterSpeed);
        Add("aperture", r.Aperture);
        Add("iso", r.Iso);
        Add("bulbSeconds", r.BulbSeconds);
        Add("exposureSeconds", r.Timings is { } t1 ? Math.Round(t1.Exposure.TotalSeconds, 3) : null);
        Add("downloadSeconds", r.Timings is { } t2 ? Math.Round(t2.Download.TotalSeconds, 3) : null);
        Add("saveSeconds", r.Timings is { } t3 ? Math.Round(t3.Save.TotalSeconds, 3) : null);
        Add("sequenceFrame", r.SequenceFrame);
        return node.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    private static JsonNode? Relative(string sessionFolder, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return Path.GetRelativePath(sessionFolder, path);
        }
        catch (ArgumentException)
        {
            return Path.GetFileName(path);
        }
    }
}
