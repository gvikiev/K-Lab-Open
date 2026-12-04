using System.Security.Cryptography;
using System.Text;

namespace PentaxK200D.Camera.Library;

/// <summary>
/// Review RV-O3 / RV-O4: the cache of a plain photo folder (analyses, thumbnails, marks) lives outside it, under
/// <c>%LocalAppData%\PentaxK200D\library\&lt;16 hex&gt;\</c>, so opening a folder never writes into it.
/// </summary>
public static class LibraryFolderLayout
{
    /// <summary>Automated runs only (sim-stability, 25 Nov 2026): a full folder path used instead of the photographer's library,
    /// so the caches of the temporary folders a run opens in Review never pile up there. Read once, like K200D_RULEFORGE_ROOT.</summary>
    public const string RootVariable = "K200D_LIBRARY_ROOT";

    public static string DefaultRoot { get; } = RootFrom(Environment.GetEnvironmentVariable);

    /// <summary>The library root for these environment variables: <see cref="RootVariable"/> when set (a full path, else
    /// <see cref="FormatException"/> - a typo in a test setup must be loud), otherwise <c>%LocalAppData%\PentaxK200D\library</c>.</summary>
    public static string RootFrom(Func<string, string?> getEnvironmentVariable)
    {
        var value = getEnvironmentVariable(RootVariable);
        if (string.IsNullOrWhiteSpace(value))
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PentaxK200D", "library");
        }

        var path = value.Trim();
        if (!Path.IsPathFullyQualified(path))
        {
            throw new FormatException($"{RootVariable}='{path}' is not a full folder path.");
        }

        return path;
    }

    /// <summary>The cache folder of <paramref name="folderPath"/>: the first 16 lowercase hex characters of SHA-256 over
    /// its normalised, upper-cased full path, so one folder spelled differently maps to one cache.</summary>
    public static string CacheFolderFor(string folderPath, string libraryRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryRoot);
        var normalised = Path.GetFullPath(folderPath).TrimEnd('\\', '/').ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalised));
        return Path.Combine(libraryRoot, Convert.ToHexStringLower(hash)[..16]);
    }
}
