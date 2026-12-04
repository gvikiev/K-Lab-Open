using System.Globalization;
using System.IO.Compression;
using System.Text;
using PentaxK200D.Camera.Services;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Diagnostics;

/// <summary>
/// FR v1.0 FR-DIA-01 (21 Nov 2026): one journal line per camera log entry - local time with offset, level and a short code,
/// then the message on the same line. The code says what kind of line it is without reading the text: <c>CAP-&lt;STAGE&gt;</c>
/// for a capture stage, <c>E-LINK</c> / <c>W-REFUSED</c> / <c>E-CAMERA</c> for failures (the same rules as
/// <see cref="CameraFailureClassifier"/>), <c>I-CAMERA</c> otherwise.
/// </summary>
public static class EventLogFormat
{
    public static string Code(CameraLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Stage is { } stage)
        {
            return "CAP-" + stage.ToString().ToUpperInvariant();
        }

        var prefix = entry.Level switch
        {
            CameraLogLevel.Error => "E-",
            CameraLogLevel.Warning => "W-",
            _ => "I-"
        };
        if (entry.Level == CameraLogLevel.Info)
        {
            return prefix + "CAMERA";
        }

        return prefix + CameraFailureClassifier.Classify(entry.Message) switch
        {
            CameraFailureKind.LinkLost => "LINK",
            CameraFailureKind.Refused => "REFUSED",
            _ => "CAMERA"
        };
    }

    public static string Line(CameraLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var level = entry.Level switch
        {
            CameraLogLevel.Error => "ERROR",
            CameraLogLevel.Warning => "WARN ",
            _ => "INFO "
        };
        var message = (entry.Message ?? string.Empty).ReplaceLineEndings(" ").Replace("  ", " ", StringComparison.Ordinal);
        return string.Create(CultureInfo.InvariantCulture,
            $"{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {level} {Code(entry)} {message}");
    }
}

/// <summary>FR v1.0 FR-DIA-01: appends journal lines to <c>events_yyyyMMdd.log</c> (by the entry's own date). Never throws -
/// a journal that cannot be written must not disturb the camera work it describes.</summary>
public sealed class EventLogFile(string directory)
{
    public const string FilePrefix = "events_";

    // Static (final review 21 Nov 2026): the app start-up and the Log page each hold an instance for the same daily file.
    private static readonly Lock _gate = new();

    public void Append(CameraLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var path = Path.Combine(directory, FilePrefix + entry.Timestamp.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
        var line = EventLogFormat.Line(entry) + Environment.NewLine;
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(directory);
                File.AppendAllText(path, line, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort, see the summary.
            }
        }
    }
}

/// <summary>FR v1.0 FR-DIA-01: keeps the log folder bounded. Only this app's own per-run and per-day logs are candidates
/// (<c>pslr_*.log</c>, <c>crash_*.log</c>, <c>events_*.log</c>, and the MCP
/// server's <c>mcp_*.log</c>); anything written today stays, whatever its size.</summary>
public static class LogRetention
{
    private static readonly string[] Patterns = ["pslr_*.log", "crash_*.log", EventLogFile.FilePrefix + "*.log", "mcp_*.log"];

    /// <summary>Deletes candidates older than <paramref name="maxAge"/>, then the oldest remaining ones until the candidates
    /// together fit <paramref name="maxTotalBytes"/>. Returns how many files were deleted. Never throws.</summary>
    public static int Prune(string directory, DateTime nowLocal, TimeSpan maxAge, long maxTotalBytes)
    {
        List<FileInfo> files;
        try
        {
            if (!Directory.Exists(directory))
            {
                return 0;
            }

            files = Patterns.SelectMany(p => new DirectoryInfo(directory).EnumerateFiles(p, SearchOption.TopDirectoryOnly))
                .DistinctBy(f => f.FullName, StringComparer.OrdinalIgnoreCase)
                .OrderBy(f => f.LastWriteTime)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        var today = nowLocal.Date;
        var deleted = 0;
        var kept = new List<FileInfo>();
        foreach (var file in files)
        {
            if (file.LastWriteTime.Date < today && nowLocal - file.LastWriteTime > maxAge && TryDelete(file))
            {
                deleted++;
            }
            else
            {
                kept.Add(file);
            }
        }

        var total = kept.Sum(f => f.Length);
        foreach (var file in kept)
        {
            if (total <= maxTotalBytes)
            {
                break;
            }

            var length = file.Length;
            if (file.LastWriteTime.Date < today && TryDelete(file))
            {
                deleted++;
                total -= length;
            }
        }

        return deleted;
    }

    private static bool TryDelete(FileInfo file)
    {
        try
        {
            file.Delete();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>
/// FR v1.0 FR-DIA-02 / FR-CON-08 (21 Nov 2026): a zip for support - the <c>.log</c> files written within
/// <c>window</c> plus <c>about.txt</c> with the facts the app passes (versions, OS, rights, settings). No photos and no
/// other files are taken; the user's profile path becomes <c>%USERPROFILE%</c> and the user name <c>&lt;user&gt;</c> in
/// everything written. The logs themselves never hold EXIF serial numbers (AGENTS.md).
/// </summary>
public static class DiagnosticsPackage
{
    /// <summary>Writes the package (replacing <paramref name="zipPath"/> if it exists). Returns how many log files went in.</summary>
    public static int Write(string zipPath, string logDirectory, IReadOnlyList<(string Name, string Value)> facts, DateTime nowLocal,
        TimeSpan window, string? userProfile, string? userName)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var logs = Directory.Exists(logDirectory)
            ? new DirectoryInfo(logDirectory).EnumerateFiles("*.log", SearchOption.TopDirectoryOnly)
                .Where(f => nowLocal - f.LastWriteTime <= window)
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : [];

        var partial = zipPath + ".partial";
        using (var archive = ZipFile.Open(partial, ZipArchiveMode.Create))
        {
            var about = new StringBuilder();
            about.AppendLine(string.Create(CultureInfo.InvariantCulture, $"K-Lab diagnostics, {nowLocal:yyyy-MM-dd HH:mm:ss}"));
            foreach (var (name, value) in facts)
            {
                about.AppendLine($"{name}: {value}");
            }

            about.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Logs included: {logs.Count} (last {window.TotalDays:0} days); no photos."));
            AddText(archive, "about.txt", Redact(about.ToString(), userProfile, userName));

            foreach (var log in logs)
            {
                string text;
                try
                {
                    // Shared read: today's journal and trace may still be open for writing.
                    using var stream = new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream);
                    text = reader.ReadToEnd();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                AddText(archive, log.Name, Redact(text, userProfile, userName));
            }
        }

        File.Move(partial, zipPath, overwrite: true);
        return logs.Count;
    }

    /// <summary>The profile path first (it contains the name) behind a token the name cannot hit, then the bare name as a
    /// whole word only ("User" is replaced, "Users" is not), then the token becomes <c>%USERPROFILE%</c>. Final review
    /// 21 Nov 2026: the name used to be replaced inside the placeholder itself ("%&lt;user&gt;PROFILE%").</summary>
    internal static string Redact(string text, string? userProfile, string? userName)
    {
        const string ProfileToken = "\u0001PROFILE\u0001";
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            text = text.Replace(Path.TrimEndingDirectorySeparator(userProfile), ProfileToken, StringComparison.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 2)
        {
            text = System.Text.RegularExpressions.Regex.Replace(
                text, $@"(?<![\p{{L}}\p{{N}}_]){System.Text.RegularExpressions.Regex.Escape(userName)}(?![\p{{L}}\p{{N}}_])", "<user>",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        }

        return text.Replace(ProfileToken, "%USERPROFILE%", StringComparison.Ordinal);
    }

    private static void AddText(ZipArchive archive, string name, string text)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(text);
    }
}
