using System.Text.Json;
using PentaxK200D.Core.Models.Analysis;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Sessions;

/// <summary>
/// ONNX plan v7 T6.9 (ADR-13 item 3): "This is intentional" for one shot or for the whole session, kept in the session's
/// <c>.k200d\advice-suppressions.json</c> beside the marks, keyed like them (<see cref="SessionMarksStore.Key"/>) so moving the session
/// folder keeps them. Same rules as <see cref="SessionMarksStore"/>: atomic writes with a <c>.bak</c>, a missing or unreadable file means
/// "nothing hidden", a corrupt file is moved aside, entries of shots that no longer exist are dropped on the next save. The photos and
/// their analysis are never touched - the advice is computed on demand and this only filters it.
/// </summary>
public static class AdviceSuppressionStore
{
    public const string FileName = "advice-suppressions.json";

    private const int Schema = 1;

    public static string FilePath(string sessionFolder) =>
        Path.Combine(sessionFolder, SessionFolderLayout.CacheFolderName, FileName);

    public static AdviceSuppressions Load(string sessionFolder) => Read(sessionFolder, moveCorruptAside: true);

    /// <summary>MCP stage 1b: like <see cref="Load"/> for a reader that must change nothing on disk - an unparseable file is
    /// reported as nothing hidden and left where it is.</summary>
    public static AdviceSuppressions Peek(string sessionFolder) => Read(sessionFolder, moveCorruptAside: false);

    private static AdviceSuppressions Read(string sessionFolder, bool moveCorruptAside)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionFolder);
        var path = FilePath(sessionFolder);
        if (!File.Exists(path))
        {
            return AdviceSuppressions.None;
        }

        SuppressionsDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<SuppressionsDto>(SessionJson.ReadShared(path), SessionJson.Options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return AdviceSuppressions.None;
        }
        catch (JsonException)
        {
            dto = null;
        }

        if (dto is null || dto.Schema != Schema)
        {
            try
            {
                if (moveCorruptAside)
                {
                    SessionJson.MoveAsideCorrupt(path, DateTimeOffset.Now);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left in place; ignored until the next successful save replaces it.
            }

            return AdviceSuppressions.None;
        }

        var frames = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var frame in dto.Frames ?? [])
        {
            if (frame is null)
            {
                continue;
            }

            var rules = (frame.Rules ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.Ordinal).ToList();
            if (!string.IsNullOrWhiteSpace(frame.Path) && rules.Count > 0)
            {
                frames[frame.Path.Replace('/', '\\').ToUpperInvariant()] = rules;
            }
        }

        return new AdviceSuppressions
        {
            SessionRules = (dto.Session ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.Ordinal).ToList(),
            FrameRules = frames
        };
    }

    /// <summary>Writes <paramref name="suppressions"/>; shots that no longer exist are left out. False with <paramref name="error"/>
    /// on an I/O failure.</summary>
    public static bool TrySave(string sessionFolder, AdviceSuppressions suppressions, out string? error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionFolder);
        ArgumentNullException.ThrowIfNull(suppressions);
        error = null;
        var dto = new SuppressionsDto
        {
            Schema = Schema,
            Session = [.. suppressions.SessionRules],
            Frames = suppressions.FrameRules
                .Where(f => f.Value.Count > 0 && File.Exists(Path.Combine(sessionFolder, f.Key)))
                .OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase)
                .Select(f => new FrameDto { Path = f.Key, Rules = [.. f.Value] })
                .ToList()
        };

        try
        {
            var cache = new DirectoryInfo(Path.Combine(sessionFolder, SessionFolderLayout.CacheFolderName));
            if (!cache.Exists)
            {
                cache.Create();
                cache.Attributes |= FileAttributes.Hidden;
            }

            SessionJson.WriteAtomically(FilePath(sessionFolder), JsonSerializer.Serialize(dto, SessionJson.Options));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }
    }

    private sealed class SuppressionsDto
    {
        public int Schema { get; set; }

        public List<string>? Session { get; set; }

        public List<FrameDto>? Frames { get; set; }
    }

    private sealed class FrameDto
    {
        public string Path { get; set; } = string.Empty;

        public List<string>? Rules { get; set; }
    }
}
