using System.Globalization;
using System.Security;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Sessions;

/// <summary>
/// JSON and file plumbing shared by <see cref="SessionStore"/> and <see cref="SessionRegistry"/>
/// (photo-sessions design §4.1-§4.3 / stage 1): camelCase, indented, UTF-8 without BOM, ISO 8601 dates with
/// offset, atomic <c>.part</c> -&gt; replace writes with a <c>.bak</c> of the previous file.
/// </summary>
internal static class SessionJson
{
    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        // These files are never embedded in HTML: write session names (often Cyrillic) and the "+02:00" of
        // a date offset as-is instead of \uXXXX escapes, so a person can read and hand-edit them.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    /// <summary>
    /// Writes <paramref name="content"/> to <paramref name="path"/> atomically, the same way
    /// <c>AppSettingsService.Save</c> writes <c>settings.json</c> (audit P1-10): a temp file first, then
    /// <see cref="File.Replace(string, string, string?)"/> keeping the previous file as <c>.bak</c>, or a plain
    /// move when there is no previous file. The temp file is named <c>.part</c> like a frame being saved
    /// (design §4.1), and is removed if anything fails, so no <c>.part</c> is left behind. May throw the
    /// ordinary I/O exceptions; callers map them to result codes.
    /// </summary>
    /// <summary>Reads a whole file without keeping a writer in another process from replacing it
    /// (<see cref="File.Replace(string, string, string?)"/> needs the readers to share writing and deleting).</summary>
    public static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Utf8NoBom);
        return reader.ReadToEnd();
    }

    public static void WriteAtomically(string path, string content)
    {
        var partPath = path + ".part";
        var backupPath = path + ".bak";
        try
        {
            using (var stream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var bytes = Utf8NoBom.GetBytes(content);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
            {
                File.Replace(partPath, path, backupPath, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(partPath, path);
            }
        }
        finally
        {
            TryDelete(partPath);
        }
    }

    /// <summary>Moves an unparseable file aside as <c>&lt;name&gt;.corrupt-yyyyMMdd-HHmmss</c> (with a numeric
    /// suffix if that name is taken) instead of overwriting it silently. Returns the new path.</summary>
    public static string MoveAsideCorrupt(string path, DateTimeOffset now)
    {
        var stem = path + ".corrupt-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var target = stem;
        for (var i = 1; File.Exists(target); i++)
        {
            target = $"{stem}-{i}";
        }

        File.Move(path, target);
        return target;
    }

    /// <summary>The I/O failures that are "ordinary" for this feature (design stage 1 rules): they become
    /// result codes, everything else is a bug and propagates.</summary>
    public static bool IsOrdinaryIoFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or SecurityException or NotSupportedException;

    public static SessionResultCode CodeFor(Exception ex) => ex switch
    {
        UnauthorizedAccessException or SecurityException => SessionResultCode.AccessDenied,
        DirectoryNotFoundException => SessionResultCode.FolderNotFound,
        _ => SessionResultCode.IoError
    };

    /// <summary>Validates and normalises a folder path: must be fully qualified; returned without a trailing
    /// separator (except for a drive root).</summary>
    public static bool TryNormalizeFolder(string? folderPath, out string fullPath, out string? error)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            error = "No folder was given.";
            return false;
        }

        try
        {
            if (!Path.IsPathFullyQualified(folderPath))
            {
                error = $"'{folderPath}' is not a full folder path.";
                return false;
            }

            fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = $"'{folderPath}' is not a valid folder path: {ex.Message}";
            return false;
        }
    }

    public static DateTimeOffset TruncateToSeconds(DateTimeOffset value) =>
        new(value.Ticks - value.Ticks % TimeSpan.TicksPerSecond, value.Offset);

    // Unknown fields travel as Dictionary<string, JsonElement> in the on-disk DTOs and as a JsonObject in the
    // Core models. The DTOs deliberately do not use [JsonExtensionData] JsonObject directly: on the .NET 10
    // runtime (verified on 10.0.15) serializing a JsonObject extension property writes "{...}" without the
    // property names, i.e. invalid JSON. The dictionary form serializes correctly.

    /// <summary>On-disk extension data -&gt; a fresh <see cref="JsonObject"/> for the model (null when empty).</summary>
    public static JsonObject? ToJsonObject(Dictionary<string, JsonElement>? extra)
    {
        if (extra is null || extra.Count == 0)
        {
            return null;
        }

        var result = new JsonObject();
        foreach (var (key, value) in extra)
        {
            result[key] = JsonNode.Parse(value.GetRawText());
        }

        return result;
    }

    /// <summary>Model extension data -&gt; on-disk form (null when empty).</summary>
    public static Dictionary<string, JsonElement>? ToExtensionData(JsonObject? extra)
    {
        if (extra is null || extra.Count == 0)
        {
            return null;
        }

        var result = new Dictionary<string, JsonElement>(extra.Count);
        foreach (var (key, value) in extra)
        {
            using var document = JsonDocument.Parse(value?.ToJsonString() ?? "null");
            result[key] = document.RootElement.Clone();
        }

        return result;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (IsOrdinaryIoFailure(ex))
        {
            // Best effort: a leftover .part is harmless (frame enumeration and loading both ignore it).
        }
    }
}

// ---- On-disk shapes (design §4.2 / §4.3). Property order here is the order written to disk. ----------------

internal sealed class SessionFileDto
{
    public int Schema { get; set; }
    public Guid? Id { get; set; }
    public string? Name { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? LastOpenedAt { get; set; }
    public SessionCameraDto? Camera { get; set; }
    public SessionOptionsDto? Options { get; set; }
    public PausedIntervalDto? Interval { get; set; }
    public string? Notes { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

internal sealed class SessionCameraDto
{
    public string? Model { get; set; }
    public string? Firmware { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

internal sealed class SessionOptionsDto
{
    public string? NamePrefix { get; set; }
    public bool? PlayCaptureSound { get; set; }
    public bool? AutoOpenInExternalApp { get; set; }
    public bool? KeepTestShots { get; set; }

    /// <summary>Kept as a string (not an enum converter) so a value from a newer version ("Heif"?) degrades
    /// to the default with a warning instead of making the whole file unreadable.</summary>
    public string? FileFormat { get; set; }

    public bool? SaveJpegCompanion { get; set; }

    /// <summary>Plan 3: {"x","y","width","height"} in native-frame fractions. A raw element, so a malformed value reads as
    /// "no region" instead of making the whole file unreadable.</summary>
    public JsonElement? AnalysisRegion { get; set; }

    /// <summary>FR v1.0 FR-CAP-04 (21 Nov 2026).</summary>
    public int? ShutterDelaySeconds { get; set; }

    /// <summary>FR v1.0 FR-AUT-03 (21 Nov 2026).</summary>
    public string? IsoBracket { get; set; }

    /// <summary>ONNX plan v7 T6.9: a string, so an unknown genre from a newer version reads as "the Settings default".</summary>
    public string? AdviceGenre { get; set; }

    /// <summary>Rules R6: written as a string. Read as any JSON value, so a newer version's list of tags or an unknown name never makes
    /// the file "corrupt" (R6 review I3): the first known name of a list is taken, anything else reads as "none".</summary>
    public JsonElement? Intent { get; set; }

    /// <summary>Rules mode RM-A2: the style pack chosen for the session; absent = none.</summary>
    public string? StylePackId { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

internal sealed class PausedIntervalDto
{
    public double? IntervalSeconds { get; set; }
    public int? TotalFrames { get; set; }
    public int? FramesTaken { get; set; }
    public int? NextFrameNumber { get; set; }
    public DateTimeOffset? PausedAt { get; set; }

    // 21 Nov 2026: the plan fields of a paused sequence (UX audit 4.2/4.4, FR-AUT-03) - written since then; before, a paused
    // bracket or ladder came back after a restart as a plain interval.
    public DateTimeOffset? StopAt { get; set; }
    public string? BracketOffsets { get; set; }
    public string? BulbLadder { get; set; }
    public string? IsoBracket { get; set; }
    public bool? PauseOnAttention { get; set; }

    /// <summary>FR v1.0 FR-INT-06: a running snapshot, not a pause.</summary>
    public bool? WasRunning { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

internal sealed class RegistryFileDto
{
    public int Schema { get; set; }
    public List<RegistryEntryDto>? Sessions { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

internal sealed class RegistryEntryDto
{
    public Guid? Id { get; set; }
    public string? Path { get; set; }
    public string? Name { get; set; }
    public DateTimeOffset? LastOpenedAt { get; set; }
}
