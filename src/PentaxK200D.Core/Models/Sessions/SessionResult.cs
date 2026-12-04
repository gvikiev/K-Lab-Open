namespace PentaxK200D.Core.Models.Sessions;

/// <summary>Outcome codes for session store/registry operations (photo-sessions design stage 1). Ordinary
/// failures - a missing folder, an unreadable file, access denied - are reported with one of these, never as
/// an exception.</summary>
public enum SessionResultCode
{
    Ok,

    /// <summary>The session was rebuilt from the folder because <c>session.json</c> was missing or corrupt.</summary>
    Recovered,

    InvalidArgument,
    FolderNotFound,

    /// <summary>The folder has no <c>session.json</c>.</summary>
    NotASession,

    /// <summary>Create refused: the folder already has a <c>session.json</c>.</summary>
    AlreadyASession,

    /// <summary><c>session.json</c> exists but cannot be parsed as a session.</summary>
    CorruptSessionFile,

    /// <summary>Relocate refused: the new folder's <c>session.json</c> belongs to a different session.</summary>
    IdMismatch,

    /// <summary>The registry has no entry with that id.</summary>
    NotInRegistry,

    AccessDenied,
    IoError,

    /// <summary><c>session.json</c> was written by a newer app version in a form this one cannot read; it is left as it is.</summary>
    NewerVersion
}

/// <summary>Result of a session operation that returns no value (photo-sessions design stage 1).</summary>
public class SessionResult
{
    public required SessionResultCode Code { get; init; }

    public bool Success => Code is SessionResultCode.Ok or SessionResultCode.Recovered;

    /// <summary>Human-readable reason for a failure; may also carry a note on success.</summary>
    public string? Message { get; init; }

    /// <summary>Non-fatal issues (e.g. "opened, but last-opened time could not be saved").</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public static SessionResult Ok(IReadOnlyList<string>? warnings = null) =>
        new() { Code = SessionResultCode.Ok, Warnings = warnings ?? [] };

    public static SessionResult Fail(SessionResultCode code, string message) =>
        new() { Code = code, Message = message };

    public override string ToString() => Message is null ? Code.ToString() : $"{Code}: {Message}";
}

/// <summary>Result of a session operation that returns a value on success.</summary>
public class SessionResult<T> : SessionResult
{
    /// <summary>The value; set when <see cref="SessionResult.Success"/> is true.</summary>
    public T? Value { get; init; }

    public static SessionResult<T> Ok(T value, IReadOnlyList<string>? warnings = null) =>
        new() { Code = SessionResultCode.Ok, Value = value, Warnings = warnings ?? [] };

    public static new SessionResult<T> Fail(SessionResultCode code, string message) =>
        new() { Code = code, Message = message };
}

/// <summary>Result of opening a session folder (photo-sessions design §4.1, §5.1 / stage 1).</summary>
public sealed class SessionOpenResult : SessionResult<PhotoSession>
{
    /// <summary>True when <c>session.json</c> was missing or corrupt and the session was rebuilt from the
    /// folder's files (<see cref="SessionResultCode.Recovered"/>).</summary>
    public bool WasRecovered => Code == SessionResultCode.Recovered;

    /// <summary>Where a corrupt <c>session.json</c> was moved to (<c>session.json.corrupt-&lt;timestamp&gt;</c>),
    /// or null when nothing was moved aside.</summary>
    public string? CorruptFileBackupPath { get; init; }

    public static SessionOpenResult Failed(SessionResultCode code, string message) =>
        new() { Code = code, Message = message };
}
