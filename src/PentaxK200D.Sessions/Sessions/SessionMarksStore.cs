using System.Text.Json;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Sessions;

/// <summary>
/// photo-sessions stage 5 (design §7, D8, decided 18.11.2026: marks live in the session's <c>.k200d\</c>, not in XMP
/// sidecars). Reads and writes <c>.k200d\marks.json</c>: one entry per frame with a rating and/or reject flag, keyed by
/// the frame's path relative to the session folder (case-insensitive), so moving the whole session folder keeps them.
/// <para>
/// The photos themselves are never touched. Writes are atomic (<c>.part</c> then replace, with a <c>.bak</c>, like
/// <c>session.json</c>). A missing or unreadable file means "no marks" - a corrupt file is moved aside, never
/// silently overwritten. Entries whose file no longer exists are dropped on the next save.
/// </para>
/// </summary>
public static class SessionMarksStore
{
    public const string FileName = "marks.json";

    private const int Schema = 1;

    public static string FilePath(string sessionFolder) =>
        Path.Combine(sessionFolder, SessionFolderLayout.CacheFolderName, FileName);

    /// <summary>The key a frame is stored under: its path relative to the session folder, backslashes, upper-cased.</summary>
    public static string Key(string sessionFolder, string filePath) =>
        Path.GetRelativePath(sessionFolder, filePath).Replace('/', '\\').ToUpperInvariant();

    /// <summary>Loads the marks of <paramref name="sessionFolder"/>; empty when there are none or the file is unreadable
    /// (an unparseable file is moved aside as <c>marks.json.corrupt-…</c>).</summary>
    public static IReadOnlyDictionary<string, FrameMark> Load(string sessionFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionFolder);
        return LoadFrom(sessionFolder, FilePath(sessionFolder));
    }

    /// <summary>Review RV-O3: loads the marks file at <paramref name="marksFilePath"/> (a session's <c>.k200d</c> or a
    /// library cache); keys stay relative to <paramref name="framesFolder"/> as stored.</summary>
    public static IReadOnlyDictionary<string, FrameMark> LoadFrom(string framesFolder, string marksFilePath) =>
        Read(framesFolder, marksFilePath, moveCorruptAside: true);

    /// <summary>MCP stage 1a: like <see cref="LoadFrom"/> for a reader that must change nothing on disk - an unparseable file
    /// is reported as no marks and left where it is.</summary>
    public static IReadOnlyDictionary<string, FrameMark> Peek(string framesFolder, string marksFilePath) =>
        Read(framesFolder, marksFilePath, moveCorruptAside: false);

    private static IReadOnlyDictionary<string, FrameMark> Read(string framesFolder, string marksFilePath, bool moveCorruptAside)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(framesFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(marksFilePath);
        var path = marksFilePath;
        var marks = new Dictionary<string, FrameMark>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path))
        {
            return marks;
        }

        string json;
        try
        {
            json = SessionJson.ReadShared(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return marks;
        }

        MarksDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<MarksDto>(json, SessionJson.Options);
        }
        catch (JsonException)
        {
            dto = null;
        }

        if (dto is null || dto.Schema != Schema)
        {
            if (moveCorruptAside)
            {
                TryMoveAside(path);
            }

            return marks;
        }

        foreach (var entry in dto.Marks ?? [])
        {
            if (string.IsNullOrWhiteSpace(entry?.Path))
            {
                continue;
            }

            var mark = new FrameMark(entry.Path, Math.Clamp(entry.Rating, 0, FrameMark.MaxRating), entry.Rejected, ParseLabel(entry.Label));
            if (!mark.IsEmpty && !IsAnotherPhoto(framesFolder, entry))
            {
                marks[NormalizeKey(entry.Path)] = mark;
            }
        }

        return marks;
    }

    /// <summary>Writes <paramref name="marks"/> (empty marks and marks of files that no longer exist are left out).
    /// Returns false with <paramref name="error"/> on an I/O failure; the photos are never affected.</summary>
    public static bool TrySave(string sessionFolder, IEnumerable<FrameMark> marks, out string? error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionFolder);
        var existing = marks.Where(m => !m.IsEmpty && File.Exists(Path.Combine(sessionFolder, m.RelativePath))).ToList();
        if (!TrySaveTo(sessionFolder, FilePath(sessionFolder), existing, out error))
        {
            return false;
        }

        try
        {
            new DirectoryInfo(Path.Combine(sessionFolder, SessionFolderLayout.CacheFolderName)).Attributes |= FileAttributes.Hidden;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // The marks are saved; only the hidden flag of a session cache is cosmetic.
        }

        return true;
    }

    /// <summary>Review RV-O3: writes <paramref name="marks"/> to <paramref name="marksFilePath"/>, creating its folder if
    /// missing (empty marks are left out; the caller decides which frames still exist).</summary>
    public static bool TrySaveTo(string marksFilePath, IEnumerable<FrameMark> marks, out string? error) =>
        TrySaveTo(null, marksFilePath, marks, out error);

    /// <summary>As <see cref="TrySaveTo(string, IEnumerable{FrameMark}, out string?)"/>, and each entry records which photo it
    /// belongs to (the file's size and creation time in <paramref name="framesFolder"/>; a file missing for now keeps the facts
    /// recorded before), so a later, different photo under the same name does not inherit it (see <see cref="IsAnotherPhoto"/>).</summary>
    public static bool TrySaveTo(string? framesFolder, string marksFilePath, IEnumerable<FrameMark> marks, out string? error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(marksFilePath);
        error = null;
        var recorded = framesFolder is null ? null : ReadRecordedFacts(marksFilePath);
        var entries = marks
            .Where(m => !m.IsEmpty)
            .OrderBy(m => m.RelativePath, StringComparer.OrdinalIgnoreCase)
            .Select(m =>
            {
                var dto = new MarkDto
                {
                    Path = m.RelativePath, Rating = Math.Clamp(m.Rating, 0, FrameMark.MaxRating), Rejected = m.IsRejected,
                    Label = m.Label == ColorLabel.None ? null : m.Label.ToString()
                };
                if (framesFolder is not null)
                {
                    if (ReadFacts(framesFolder, m.RelativePath) is { } facts)
                    {
                        (dto.Created, dto.Size) = facts;
                    }
                    else if (recorded!.TryGetValue(NormalizeKey(m.RelativePath), out var kept))
                    {
                        (dto.Created, dto.Size) = kept;
                    }
                }

                return dto;
            })
            .ToList();

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(marksFilePath)!);
            SessionJson.WriteAtomically(marksFilePath, JsonSerializer.Serialize(new MarksDto { Schema = Schema, Marks = entries }, SessionJson.Options));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }
    }

    // FAT (a card) keeps creation times to 10 ms, some shares to 2 s.
    private static readonly TimeSpan CreatedTolerance = TimeSpan.FromSeconds(2);

    private static string NormalizeKey(string relativePath) => relativePath.Replace('/', '\\').ToUpperInvariant();

    /// <summary>A mark belongs to another photo only when BOTH recorded facts differ from the file now under its name: a photo
    /// edited in place keeps its creation time, the same photo copied in again keeps its size, a new photo (a reformatted card
    /// restarting at IMGP0001) changes both. An entry without facts (older file) or a file missing for now keeps its mark.
    /// Known limit: Windows "tunnels" the creation time of a file deleted and re-created under one name within ~15 s.</summary>
    private static bool IsAnotherPhoto(string framesFolder, MarkDto entry) =>
        entry.Created is { } created && entry.Size is { } size && IsAnotherPhoto(framesFolder, entry.Path, (created, size));

    private static bool IsAnotherPhoto(string framesFolder, string relativePath, (DateTime Created, long Size) recorded) =>
        ReadFacts(framesFolder, relativePath) is { } now
        && now.Size != recorded.Size && (now.Created - recorded.Created).Duration() > CreatedTolerance;

    /// <summary>Review finding (24 Nov 2026): the marks among <paramref name="marks"/> whose file was replaced by another photo since
    /// <paramref name="marksFilePath"/> recorded it - a document kept open must drop them before saving, or the old mark would be
    /// written with the new photo's facts.</summary>
    internal static IReadOnlyList<FrameMark> MarksOfReplacedPhotos(string framesFolder, string marksFilePath, IEnumerable<FrameMark> marks)
    {
        var recorded = ReadRecordedFacts(marksFilePath);
        return recorded.Count == 0
            ? []
            : marks.Where(m => recorded.TryGetValue(NormalizeKey(m.RelativePath), out var facts) && IsAnotherPhoto(framesFolder, m.RelativePath, facts))
                .ToList();
    }

    private static (DateTime Created, long Size)? ReadFacts(string framesFolder, string relativePath)
    {
        try
        {
            var file = new FileInfo(Path.Combine(framesFolder, relativePath));
            return file.Exists ? (file.CreationTimeUtc, file.Length) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The facts the current marks file recorded, by key; empty when it is missing or unreadable (never moved aside here).</summary>
    private static Dictionary<string, (DateTime Created, long Size)> ReadRecordedFacts(string marksFilePath)
    {
        var facts = new Dictionary<string, (DateTime, long)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(marksFilePath)
                || JsonSerializer.Deserialize<MarksDto>(SessionJson.ReadShared(marksFilePath), SessionJson.Options) is not { Schema: Schema } dto)
            {
                return facts;
            }

            foreach (var entry in dto.Marks ?? [])
            {
                if (!string.IsNullOrWhiteSpace(entry?.Path) && entry.Created is { } created && entry.Size is { } size)
                {
                    facts[NormalizeKey(entry.Path)] = (created, size);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // No recorded facts: a missing file's mark is written without them and is kept as before.
        }

        return facts;
    }

    private static void TryMoveAside(string path)
    {
        try
        {
            SessionJson.MoveAsideCorrupt(path, DateTimeOffset.Now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left in place; it is ignored until the next successful save replaces it.
        }
    }

    private sealed class MarksDto
    {
        public int Schema { get; set; }

        public List<MarkDto>? Marks { get; set; }
    }

    private sealed class MarkDto
    {
        public string Path { get; set; } = string.Empty;

        public int Rating { get; set; }

        public bool Rejected { get; set; }

        /// <summary>FR v1.0 FR-SES-04 (21 Nov 2026): the colour label by name; a name this version does not know reads as none.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? Label { get; set; }

        /// <summary>Which photo the mark belongs to: the file's creation time (UTC) and size when it was saved. Absent in older files.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public DateTime? Created { get; set; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public long? Size { get; set; }
    }

    private static ColorLabel ParseLabel(string? text) =>
        Enum.TryParse<ColorLabel>(text, ignoreCase: true, out var label) && Enum.IsDefined(label) && !int.TryParse(text, out _)
            ? label
            : ColorLabel.None;
}
