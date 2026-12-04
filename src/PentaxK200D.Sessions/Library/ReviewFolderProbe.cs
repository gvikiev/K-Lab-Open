namespace PentaxK200D.Camera.Library;

/// <summary>Review RV-E4: whether the folder Review shows is still there (a removed drive, a renamed folder).</summary>
public static class ReviewFolderProbe
{
    public static bool Exists(string folderPath)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(folderPath) && Directory.Exists(folderPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
