using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Core.Services;

/// <summary>
/// The list of sessions the app knows about, <c>%AppData%\PentaxK200D\sessions.json</c> (photo-sessions design
/// §4.3, D6, D9 / stage 1). Needed because session folders can be anywhere (D1).
/// <para>
/// Thread-safe: writes are serialized and each one is atomic with a <c>.bak</c> of the previous file. A corrupt
/// registry file is moved aside as <c>.corrupt-&lt;timestamp&gt;</c> and the list starts empty - it never
/// crashes startup. Ordinary failures come back as <see cref="SessionResult"/> codes, not exceptions.
/// </para>
/// </summary>
public interface ISessionRegistry
{
    /// <summary>Set when loading the registry hit a problem (corrupt file moved aside, unreadable file,
    /// skipped invalid entries) - something the start window may show once. Null otherwise.</summary>
    string? LoadWarning { get; }

    /// <summary>Full path of the registry file this instance reads and writes (shown in the start window's empty state
    /// so a missing list can be diagnosed).</summary>
    string FilePath { get; }

    /// <summary>All entries, most recently opened first, each with
    /// <see cref="SessionRegistryEntry.IsFolderAvailable"/> computed now. Entries whose folder is missing are
    /// flagged, never removed. Checks every folder's existence, so a disconnected network drive can make this
    /// slow: call it off the UI thread.</summary>
    IReadOnlyList<SessionRegistryEntry> GetEntries();

    /// <summary>Adds the session or updates its path/name/last-opened time, matched by id. Another entry
    /// pointing at the same folder with a different id (e.g. after a corrupt <c>session.json</c> was
    /// recovered with a new id) is replaced, so one folder never appears twice.</summary>
    SessionResult AddOrTouch(SessionRegistryEntry entry);

    /// <inheritdoc cref="AddOrTouch(SessionRegistryEntry)"/>
    SessionResult AddOrTouch(PhotoSession session);

    /// <summary>
    /// "Remove from list" (design §5.3 action 1, the default; D9): drops the entry and never touches the
    /// folder or its files.
    /// <para>
    /// "Delete session folder to the Recycle Bin" (§5.3 action 2) is deliberately not part of this contract:
    /// it stays in the App, using the same <c>SHFileOperation</c> mechanism as <c>ShotTrash</c> (stage 2).
    /// The App recycles the folder first and then calls this method to drop the entry.
    /// </para>
    /// </summary>
    SessionResult Remove(Guid id);

    /// <summary>"Locate..." for a session whose folder moved (design §4.3): reads
    /// <c>session.json</c> in <paramref name="newFolderPath"/> and, only if its id matches
    /// <paramref name="id"/>, updates the entry's path (and name, from that file). Refused with
    /// <see cref="SessionResultCode.IdMismatch"/> otherwise.</summary>
    SessionResult<SessionRegistryEntry> Relocate(Guid id, string newFolderPath);
}
