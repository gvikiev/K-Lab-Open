using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Sessions;

/// <summary>
/// Lists the frames in one directory level (photo-sessions design §4.1, §7 / stage 1). Uses only the
/// metadata <see cref="DirectoryInfo.EnumerateFiles(string, EnumerationOptions)"/> already returns (name, size,
/// last-write time), so ~1000 files take milliseconds and no file is ever opened, let alone decoded.
/// </summary>
public static class SessionFrameScanner
{
    private static readonly EnumerationOptions TopLevelOnly = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        MatchType = MatchType.Simple
    };

    /// <summary>Scans <paramref name="directory"/> (non-recursive, so <c>_test</c> and <c>.k200d</c> are never
    /// part of a root scan). Throws ordinary I/O exceptions; the caller maps them.</summary>
    public static List<SessionFrame> Scan(string directory, bool isTestShot)
    {
        var raws = new List<FileInfo>();
        var jpegsByBaseName = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*", TopLevelOnly))
        {
            var name = file.Name;
            if (name.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(SessionFolderLayout.SessionFileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var extension = Path.GetExtension(name);
            if (IsRaw(extension))
            {
                raws.Add(file);
            }
            else if (IsJpeg(extension))
            {
                var baseName = Path.GetFileNameWithoutExtension(name);
                if (!jpegsByBaseName.TryGetValue(baseName, out var list))
                {
                    jpegsByBaseName[baseName] = list = [];
                }

                list.Add(file);
            }
        }

        var frames = new List<SessionFrame>(raws.Count + jpegsByBaseName.Count);

        // Deterministic pairing: PEF before DNG, ".jpg" before ".jpeg" if a folder somehow has both.
        raws.Sort(static (a, b) =>
        {
            var byExtension = RawRank(a.Extension).CompareTo(RawRank(b.Extension));
            return byExtension != 0 ? byExtension : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        foreach (var raw in raws)
        {
            FileInfo? companion = null;
            if (jpegsByBaseName.TryGetValue(Path.GetFileNameWithoutExtension(raw.Name), out var candidates) && candidates.Count > 0)
            {
                candidates.Sort(static (a, b) => a.Name.Length.CompareTo(b.Name.Length));
                companion = candidates[0];
                candidates.RemoveAt(0);
            }

            frames.Add(new SessionFrame
            {
                FilePath = raw.FullName,
                CompanionFilePath = companion?.FullName,
                FileTimeUtc = new DateTimeOffset(raw.LastWriteTimeUtc, TimeSpan.Zero),
                TotalBytes = raw.Length + (companion?.Length ?? 0),
                IsTestShot = isTestShot
            });
        }

        foreach (var jpeg in jpegsByBaseName.Values.SelectMany(static list => list))
        {
            frames.Add(new SessionFrame
            {
                FilePath = jpeg.FullName,
                FileTimeUtc = new DateTimeOffset(jpeg.LastWriteTimeUtc, TimeSpan.Zero),
                TotalBytes = jpeg.Length,
                IsTestShot = isTestShot
            });
        }

        // Newest first; same-second ties fall back to name, descending, so "_0002" sorts above "_0001".
        frames.Sort(static (a, b) =>
        {
            var byTime = b.FileTimeUtc.CompareTo(a.FileTimeUtc);
            return byTime != 0 ? byTime : string.Compare(b.FilePath, a.FilePath, StringComparison.OrdinalIgnoreCase);
        });

        return frames;
    }

    private static int RawRank(string extension) => extension.Equals(".pef", StringComparison.OrdinalIgnoreCase) ? 0 : 1;

    private static bool IsRaw(string extension) =>
        extension.Equals(".pef", StringComparison.OrdinalIgnoreCase) || extension.Equals(".dng", StringComparison.OrdinalIgnoreCase);

    private static bool IsJpeg(string extension) =>
        extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
}
