namespace PentaxK200D.Camera.Sessions;

/// <summary>What a backup copy did: null <see cref="Error"/> when every file of the frame arrived.</summary>
public sealed record BackupResult(string? Error);

/// <summary>
/// FR v1.0 FR-TRF-09 (21 Nov 2026): the optional second copy of every kept frame - for example on an external drive - in
/// <c>&lt;backup root&gt;\&lt;session folder name&gt;\</c>. The same copy rules as the export (<see cref="ShotExporter"/>): the original
/// is only read, nothing in the backup is overwritten, a file lands as <c>.partial</c> and is renamed when complete. The
/// backup root must exist (a drive that is not connected is reported, not created), and may not be the session folder or
/// inside it. Never throws.
/// </summary>
public static class BackupCopier
{
    public static BackupResult Copy(string backupRoot, string sessionFolder, ExportShot shot)
    {
        ArgumentNullException.ThrowIfNull(shot);
        if (ShotExporter.DestinationRefusal(backupRoot, sessionFolder) is { } refusal)
        {
            return new BackupResult($"Backup folder: {refusal}");
        }

        try
        {
            var target = Path.Combine(backupRoot, Path.GetFileName(Path.TrimEndingDirectorySeparator(sessionFolder)));
            // Final review 21 Nov 2026: a backup root that holds the session (D:\Sessions for D:\Sessions\Wedding) would make
            // the target the session folder itself - copies would land beside the originals as new shots.
            if (SessionFolderDeletionGuard.IsSameOrParent(sessionFolder, target))
            {
                return new BackupResult("Backup folder: it contains this session's folder, so the copy would land in the session itself. Pick a folder outside it.");
            }

            Directory.CreateDirectory(target);
            var result = ShotExporter.Export([shot], target, CancellationToken.None);
            return new BackupResult(result.Failures.Count == 0 ? null : string.Join(" ", result.Failures));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new BackupResult(ex.Message);
        }
    }
}
