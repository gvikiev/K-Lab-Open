using System.Text.Json;
using System.Text.Json.Serialization;
using PentaxK200D.Camera.Sessions;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Workflow;

/// <summary>
/// 18 Nov 2026 UX audit 4.3: the app-wide list of <see cref="ShootingPreset"/>s in one JSON file (by default
/// <c>%AppData%\PentaxK200D\presets.json</c>), shared by every session. Written atomically with a <c>.bak</c>, like
/// <c>session.json</c> and <c>settings.json</c>; unknown top-level fields from a newer version are kept. A corrupt file
/// is moved aside and reads as "no presets" - never silently overwritten.
/// </summary>
public sealed class PresetStore
{
    private const int Schema = 1;

    private static readonly JsonSerializerOptions Options = new(SessionJson.Options)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _filePath;

    public PresetStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PentaxK200D", "presets.json");
    }

    public string FilePath => _filePath;

    public IReadOnlyList<ShootingPreset> Load()
    {
        if (!File.Exists(_filePath))
        {
            return [];
        }

        try
        {
            var dto = JsonSerializer.Deserialize<PresetsDto>(File.ReadAllText(_filePath, SessionJson.Utf8NoBom), Options);
            if (dto is not null && dto.Schema == Schema)
            {
                return (dto.Presets ?? [])
                    .Where(p => !string.IsNullOrWhiteSpace(p.Name))
                    .GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.Last() with { Name = g.Key })
                    .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            if (ex is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }

        try
        {
            SessionJson.MoveAsideCorrupt(_filePath, DateTimeOffset.Now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return [];
    }

    /// <summary>Writes <paramref name="presets"/>; false with <paramref name="error"/> on an I/O failure.</summary>
    public bool TrySave(IEnumerable<ShootingPreset> presets, out string? error)
    {
        error = null;
        try
        {
            Dictionary<string, JsonElement>? extension = null;
            if (File.Exists(_filePath))
            {
                try
                {
                    extension = JsonSerializer.Deserialize<PresetsDto>(File.ReadAllText(_filePath, SessionJson.Utf8NoBom), Options)?.ExtensionData;
                }
                catch (JsonException)
                {
                    extension = null;
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var dto = new PresetsDto
            {
                Schema = Schema,
                Presets = presets.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
                ExtensionData = extension
            };
            SessionJson.WriteAtomically(_filePath, JsonSerializer.Serialize(dto, Options));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            error = ex.Message;
            return false;
        }
    }

    // ---- FR v1.0 FR-AUT-04 (21 Nov 2026): exchange with another computer -----------------------------------------------------
    // An export is the same document as presets.json ({"schema":1,"presets":[...]}), so either file can be imported. A newer
    // schema is refused with a message rather than half-read; unknown fields of a preset are ignored. Import never overwrites:
    // a name that exists already gets " (imported)".

    /// <summary>Writes <paramref name="presets"/> to <paramref name="path"/> (atomically, like presets.json).</summary>
    public static bool TryExport(string path, IEnumerable<ShootingPreset> presets, out string? error)
    {
        error = null;
        try
        {
            var dto = new PresetsDto { Schema = Schema, Presets = presets.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList() };
            SessionJson.WriteAtomically(path, JsonSerializer.Serialize(dto, Options));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>The presets of an exported (or presets.json) file; empty with <paramref name="error"/> when it is not one.</summary>
    public static IReadOnlyList<ShootingPreset> ReadExport(string path, out string? error)
    {
        error = null;
        try
        {
            var dto = JsonSerializer.Deserialize<PresetsDto>(File.ReadAllText(path, SessionJson.Utf8NoBom), Options);
            if (dto is null || dto.Schema != Schema)
            {
                error = dto is { Schema: > Schema }
                    ? "The file was written by a newer version of the app."
                    : "The file is not a K-Lab preset file.";
                return [];
            }

            return (dto.Presets ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Name)).Select(p => p with { Name = p.Name.Trim() }).ToList();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            error = ex is JsonException ? "The file is not a K-Lab preset file." : ex.Message;
            return [];
        }
    }

    /// <summary><paramref name="existing"/> plus <paramref name="imported"/>; an imported name already taken (case-insensitive)
    /// becomes "Name (imported)", "Name (imported 2)", … Returns how many were renamed.</summary>
    public static (IReadOnlyList<ShootingPreset> Merged, int Renamed) Merge(IEnumerable<ShootingPreset> existing, IEnumerable<ShootingPreset> imported)
    {
        var merged = existing.ToList();
        var taken = new HashSet<string>(merged.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        var renamed = 0;
        foreach (var preset in imported)
        {
            var name = preset.Name;
            if (taken.Contains(name))
            {
                renamed++;
                name = $"{preset.Name} (imported)";
                for (var n = 2; taken.Contains(name); n++)
                {
                    name = $"{preset.Name} (imported {n.ToString(System.Globalization.CultureInfo.InvariantCulture)})";
                }
            }

            taken.Add(name);
            merged.Add(preset with { Name = name });
        }

        return (merged, renamed);
    }

    private sealed class PresetsDto
    {
        public int Schema { get; set; }

        public List<ShootingPreset>? Presets { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }
    }
}
