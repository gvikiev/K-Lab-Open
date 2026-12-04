using System.Reflection;

namespace PentaxK200D.Camera.Simulation;

/// <summary>One image the simulated camera "shoots": the bytes to write, the file extension and where it came from.</summary>
public sealed record SimulatedFrame(byte[] Bytes, string Extension, string SourceName);

/// <summary>Supplies the pictures the simulated camera hands out. Implementations must be safe to call from one thread at a time
/// (the simulator serialises its operations, as the real service does).</summary>
public interface ISimulatedFrameSource
{
    /// <summary>The next JPEG frame (round-robin from <paramref name="offset"/> so that a seed gives a repeatable order).</summary>
    SimulatedFrame NextJpeg(int offset);

    /// <summary>The next RAW (.pef/.dng) sample for <paramref name="extension"/> ("pef" or "dng"), or null when none is available
    /// (the built-in frames are JPEG only - the simulator then refuses a RAW shot with a clear message instead of faking a RAW file).</summary>
    SimulatedFrame? NextRaw(string extension, int offset);
}

/// <summary>
/// The three built-in synthetic frames (portrait / product / landscape drawings, no real photographs) embedded in this assembly,
/// 1536 x 1024 JPEG with only a Make/Model EXIF tag - deliberately no exposure data, so the analysis never shows settings that
/// contradict what the simulated shot was "taken" with.
/// </summary>
public sealed class EmbeddedFrameSource : ISimulatedFrameSource
{
    private readonly SimulatedFrame[] _frames;
    private int _next;

    public EmbeddedFrameSource()
    {
        var assembly = typeof(EmbeddedFrameSource).Assembly;
        _frames = assembly.GetManifestResourceNames()
            .Where(n => n.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) && n.Contains("Simulation", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(n =>
            {
                using var stream = assembly.GetManifestResourceStream(n)!;
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                return new SimulatedFrame(memory.ToArray(), "jpg", n);
            })
            .ToArray();

        if (_frames.Length == 0)
        {
            throw new InvalidOperationException("The simulator's built-in sample frames are missing from the assembly.");
        }
    }

    public SimulatedFrame NextJpeg(int offset) => _frames[(int)((uint)(_next++ + offset) % (uint)_frames.Length)];

    public SimulatedFrame? NextRaw(string extension, int offset) => null;
}

/// <summary>Hands out the photos found in a folder: .jpg/.jpeg for normal shots, .pef/.dng for RAW shots. The folder is re-read on every
/// call so that files copied in while the app runs are picked up; with no usable file it falls back to the built-in frames (JPEG only).</summary>
public sealed class FolderFrameSource : ISimulatedFrameSource
{
    private readonly string _folder;
    private readonly EmbeddedFrameSource _fallback = new();
    private int _nextJpeg;
    private int _nextRaw;

    public FolderFrameSource(string folder) => _folder = folder;

    public SimulatedFrame NextJpeg(int offset)
    {
        var files = List("*.jpg", "*.jpeg");
        return files.Count == 0 ? _fallback.NextJpeg(offset) : Read(files[(int)((uint)(_nextJpeg++ + offset) % (uint)files.Count)], "jpg");
    }

    public SimulatedFrame? NextRaw(string extension, int offset)
    {
        var files = List("*." + extension);
        return files.Count == 0 ? null : Read(files[(int)((uint)(_nextRaw++ + offset) % (uint)files.Count)], extension);
    }

    private List<string> List(params string[] patterns)
    {
        if (!Directory.Exists(_folder))
        {
            return [];
        }

        return patterns
            .SelectMany(p => Directory.EnumerateFiles(_folder, p, SearchOption.TopDirectoryOnly))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static SimulatedFrame Read(string path, string extension) =>
        new(File.ReadAllBytes(path), extension, Path.GetFileName(path));
}
