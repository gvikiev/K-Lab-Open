namespace PentaxK200D.Core.Models.Sessions;

/// <summary>
/// Fixed names inside a photo-session folder (photo-sessions design §4.1 / stage 1). Frames live directly in
/// the folder root so NINA/SharpCap/Lightroom "watch folder" setups keep working; everything else here is
/// either the session index or disposable.
/// </summary>
public static class SessionFolderLayout
{
    /// <summary>The session index file, visible on purpose so the user can tell the folder is a session.</summary>
    public const string SessionFileName = "session.json";

    /// <summary>Hidden cache folder (thumbnails, analysis results; design §4.4). Deleting it loses nothing.</summary>
    public const string CacheFolderName = ".k200d";

    /// <summary>Kept test shots (roadmap A5). The single definition - the App's <c>CaptureViewModel</c> uses it since photo-sessions stage 2.</summary>
    public const string TestShotFolderName = "_test";

    /// <summary>Hidden holding folder for frames moved to the trash while their Undo window is open; the App's ShotTrash
    /// uses it, and the frame numbering looks into it so a staged frame's number is never taken again.</summary>
    public const string TrashFolderName = ".k200d-trash";
}
