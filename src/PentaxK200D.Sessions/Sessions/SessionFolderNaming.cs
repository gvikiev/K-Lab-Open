using System.Globalization;
using System.Text;

namespace PentaxK200D.Camera.Sessions;

/// <summary>
/// Pure helpers for the start window's "New session" form (photo-sessions stage 2 / §5.1, D1): the default
/// folder <c>&lt;root&gt;\&lt;yyyy-MM-dd&gt; &lt;name&gt;</c>, with characters Windows does not allow in a folder name
/// replaced. No file system access, so it is unit-tested directly (the disk checks live in SessionFolderInspector.cs -
/// photo-sessions stage 2 review).
/// </summary>
public static class SessionFolderNaming
{
    /// <summary>Longest session-name part kept in a folder name, so a pasted paragraph cannot push the full path
    /// past what Explorer and the camera service can handle.</summary>
    public const int MaxNameLength = 80;

    // Windows' reserved device names: a folder called "CON" or "NUL" cannot be created or opened normally.
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    // Path.GetInvalidFileNameChars() plus the characters Windows rejects regardless of the host OS.
    private static readonly HashSet<char> InvalidChars =
        [.. Path.GetInvalidFileNameChars(), '<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>
    /// Makes <paramref name="text"/> usable as one folder-name segment: invalid characters (and control
    /// characters) become <c>_</c>, runs of white space collapse to one space, leading/trailing spaces and
    /// trailing dots are removed (Windows drops them silently), the length is capped at
    /// <see cref="MaxNameLength"/>, and a reserved device name gets a trailing <c>_</c>. Returns an empty string
    /// when nothing usable is left.
    /// </summary>
    public static string SanitizeFolderSegment(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        var lastWasSpace = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!lastWasSpace)
                {
                    builder.Append(' ');
                }

                lastWasSpace = true;
                continue;
            }

            lastWasSpace = false;
            builder.Append(InvalidChars.Contains(c) || char.IsControl(c) ? '_' : c);
        }

        var result = builder.ToString().Trim();
        if (result.Length > MaxNameLength)
        {
            result = result[..MaxNameLength];
        }

        result = result.TrimEnd('.', ' ');
        if (result.Length == 0)
        {
            return string.Empty;
        }

        // "CON", "con.txt" and "COM1 " are all the device on Windows - only the part before the first dot counts.
        var stem = result.Split('.')[0].TrimEnd();
        return ReservedNames.Contains(stem) ? stem + "_" + result[stem.Length..] : result;
    }

    /// <summary>
    /// Default folder name for a new session: <c>yyyy-MM-dd name</c> (invariant digits), or just the date when
    /// the name has nothing usable in it (design D1, §5.1).
    /// </summary>
    public static string BuildFolderName(DateTime date, string? sessionName)
    {
        var datePart = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var namePart = SanitizeFolderSegment(sessionName);
        return namePart.Length == 0 ? datePart : $"{datePart} {namePart}";
    }

    /// <summary>
    /// <c>&lt;root&gt;\&lt;yyyy-MM-dd&gt; &lt;name&gt;</c>, or null when <paramref name="root"/> is blank or not a full
    /// path (the form then leaves the folder for the user to choose).
    /// </summary>
    public static string? BuildDefaultFolderPath(string? root, DateTime date, string? sessionName)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }

        try
        {
            var trimmed = root.Trim();
            if (!Path.IsPathFullyQualified(trimmed))
            {
                return null;
            }

            return Path.Combine(Path.GetFullPath(trimmed), BuildFolderName(date, sessionName));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>The prefix as the camera service writes it into a file name: characters Windows rejects removed, ".." removed,
    /// trimmed; "capture" when nothing is left. Kept in step with <c>PentaxPslrCameraService.SanitizeFileNamePrefix</c>
    /// (this project cannot reference the camera one).</summary>
    public static string CleanFilePrefix(string? prefix)
    {
        var cleaned = string.Concat((prefix ?? string.Empty).Where(c => Array.IndexOf(Path.GetInvalidFileNameChars(), c) < 0))
            .Replace("..", string.Empty, StringComparison.Ordinal)
            .Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "capture" : cleaned;
    }

    /// <summary>The prefix of the next kept frame: <c>{sessionPrefix}_{n:0000}</c> with n one above the highest number any
    /// file of the folder already carries (moved from CaptureViewModel, 21 Nov 2026). An unreadable or missing folder starts
    /// at 1.</summary>
    public static string NextSequentialPrefix(string outputDirectory, string sessionPrefix)
    {
        // Audit 2 Dec 2026: the camera service strips characters Windows does not allow in a file name (a prefix "Trip: Paris" is
        // saved as "Trip Paris_0001"), so the scan must look for the cleaned prefix - with the raw one it never found its own files
        // and every frame was numbered 0001 (then given a suffix by the service instead).
        sessionPrefix = CleanFilePrefix(sessionPrefix);
        var searchPrefix = sessionPrefix + "_";
        var maxCounter = 0;
        // Review 21 Nov 2026: frames waiting in the trash holding folder (their Undo window still open) keep their number.
        var trash = Path.Combine(outputDirectory, PentaxK200D.Core.Models.Sessions.SessionFolderLayout.TrashFolderName);
        try
        {
            var files = Directory.EnumerateFiles(outputDirectory);
            if (Directory.Exists(trash))
            {
                files = files.Concat(Directory.EnumerateFiles(trash, "*", SearchOption.AllDirectories));
            }

            foreach (var file in files)
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (name.StartsWith(searchPrefix, StringComparison.Ordinal)
                    && int.TryParse(name[searchPrefix.Length..], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n)
                    && n > maxCounter)
                {
                    maxCounter = n;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return $"{sessionPrefix}_{(maxCounter + 1).ToString("0000", System.Globalization.CultureInfo.InvariantCulture)}";
    }
}
