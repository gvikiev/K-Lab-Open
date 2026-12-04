using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Core.Services;

/// <summary>
/// Reads and writes a photo-session folder's <c>session.json</c> and lists its frames (photo-sessions design
/// §4.1, §4.2, §5.1 / stage 1).
/// <para>
/// Contract: never writes inside frame files; never stores a camera serial number; ordinary failures (missing
/// folder, unreadable file, access denied) come back as <see cref="SessionResult"/> codes, not exceptions.
/// Safe to call from a background thread. Listing reads directory metadata only, never pixel data.
/// </para>
/// </summary>
public interface ISessionStore
{
    /// <summary>
    /// Creates a new session in <paramref name="folderPath"/> (created if missing). Refused with
    /// <see cref="SessionResultCode.AlreadyASession"/> when the folder already has <c>session.json</c>. A
    /// non-empty folder without one is allowed and its files stay untouched (design D12, §5.1) - asking the
    /// user first is the caller's job. Writes <c>session.json</c> with a new id and creates the hidden
    /// <c>.k200d</c> cache folder.
    /// </summary>
    SessionResult<PhotoSession> Create(string folderPath, string name, SessionOptions options, SessionCameraInfo? camera = null);

    /// <summary>Reads <c>session.json</c> without changing anything on disk. Fails with
    /// <see cref="SessionResultCode.NotASession"/> or <see cref="SessionResultCode.CorruptSessionFile"/>
    /// when there is no usable file.</summary>
    SessionResult<PhotoSession> Read(string folderPath);

    /// <summary>Like <see cref="Read"/>, then stamps <see cref="PhotoSession.LastOpenedAt"/> with now and
    /// saves. If only that save fails (e.g. a read-only medium) the open still succeeds, with a warning.</summary>
    SessionOpenResult Open(string folderPath);

    /// <summary>
    /// Opening a session to shoot in it (the start window's Session target) and self-healing open (design §4.1, D12;
    /// Review RV-O5: Review never calls this - it uses <see cref="Read"/>, which writes nothing): opens the session if
    /// <c>session.json</c> is valid; otherwise rebuilds one from the folder (name = folder name, createdAt =
    /// earliest frame file time or the folder's creation time), moving a corrupt file aside as
    /// <c>session.json.corrupt-&lt;timestamp&gt;</c> first, and writes a new <c>session.json</c>. The result's
    /// <see cref="SessionOpenResult.WasRecovered"/> says which happened.
    /// </summary>
    SessionOpenResult OpenOrRecover(string folderPath);

    /// <summary>Atomically writes <paramref name="session"/> to <c>session.json</c> in its
    /// <see cref="PhotoSession.FolderPath"/> (<c>.part</c> then replace, previous version kept as <c>.bak</c>).
    /// Does not create a missing folder.</summary>
    SessionResult Save(PhotoSession session);

    /// <summary>Kept frames in the folder root, newest first: <c>.PEF</c>/<c>.DNG</c>/<c>.JPG</c>/<c>.JPEG</c>
    /// (any case), a RAW paired with its same-base-name JPEG as one frame. Excludes <c>_test</c>,
    /// <c>.k200d</c>, <c>*.part</c> and <c>session.json*</c>.</summary>
    SessionResult<IReadOnlyList<SessionFrame>> EnumerateFrames(string folderPath);

    /// <summary>Kept test shots in the session's <c>_test</c> subfolder, newest first (empty when it does not
    /// exist).</summary>
    SessionResult<IReadOnlyList<SessionFrame>> EnumerateTestShots(string folderPath);

    /// <summary>Counts and newest frame for the start window. Never fails: a missing or unreadable folder
    /// comes back with <see cref="SessionSummary.IsFolderAvailable"/> = false.</summary>
    SessionSummary GetSummary(string folderPath);
}
