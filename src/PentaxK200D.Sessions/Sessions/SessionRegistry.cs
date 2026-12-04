using System.Text.Json;
using PentaxK200D.Core.Models.Sessions;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Sessions;

/// <summary>
/// File-backed <see cref="ISessionRegistry"/>: <c>%AppData%\PentaxK200D\sessions.json</c> (photo-sessions
/// design §4.3, D6, D9 / stage 1). Loaded lazily on first use and kept in memory; every change is written
/// atomically with a <c>.bak</c> of the previous file (same scheme as <c>settings.json</c>, audit P1-10), and
/// the in-memory list only changes once that write succeeded. All access is serialized on one lock, so it is
/// safe to call from background threads.
/// </summary>
public sealed class SessionRegistry : ISessionRegistry
{
    private const int CurrentSchemaVersion = 1;

    private readonly string _filePath;
    private readonly ISessionStore _store;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();

    private List<SessionRegistryEntry>? _entries;

    /// <summary>Last-write time (UTC) of <see cref="FilePath"/> when <see cref="_entries"/> was loaded or last written by
    /// this instance; null when the file did not exist. A different stamp on disk means the file was created or changed
    /// outside this instance (another app instance, a tool, a file that did not exist at the first read), so the list
    /// is re-read instead of serving a stale cache - the first read used to cache "no file = empty" for the whole
    /// process (photo-sessions stage 2 start-window fix).</summary>
    private DateTime? _loadedStamp;
    private Dictionary<string, JsonElement>? _extra;
    private int _schema = CurrentSchemaVersion;
    private string? _loadWarning;

    /// <summary>The registry file in production: <c>%AppData%\PentaxK200D\sessions.json</c>.</summary>
    public static string DefaultFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PentaxK200D",
        "sessions.json");

    /// <param name="store">Used by <see cref="Relocate"/> to read the candidate folder's session id.</param>
    /// <param name="filePath">Registry file; defaults to <see cref="DefaultFilePath"/> (tests pass a temp path).</param>
    /// <param name="timeProvider">Clock for corrupt-file timestamps; defaults to the system clock.</param>
    public SessionRegistry(ISessionStore store, string? filePath = null, TimeProvider? timeProvider = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _filePath = filePath ?? DefaultFilePath;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>The registry file this instance reads and writes.</summary>
    public string FilePath => _filePath;

    /// <inheritdoc />
    public string? LoadWarning
    {
        get
        {
            lock (_gate)
            {
                return _loadWarning;
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<SessionRegistryEntry> GetEntries()
    {
        List<SessionRegistryEntry> snapshot;
        lock (_gate)
        {
            if (!TryEnsureLoaded(out _))
            {
                return [];
            }

            snapshot = [.. _entries!];
        }

        // Folder checks happen outside the lock: on a disconnected network drive they can take seconds, and
        // nothing here needs to block writers meanwhile.
        return snapshot
            .OrderByDescending(static e => e.LastOpenedAt)
            .Select(static e => e with { IsFolderAvailable = FolderExists(e.Path) })
            .ToList();
    }

    /// <inheritdoc />
    public SessionResult AddOrTouch(PhotoSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return AddOrTouch(new SessionRegistryEntry
        {
            Id = session.Id,
            Path = session.FolderPath,
            Name = session.Name,
            LastOpenedAt = session.LastOpenedAt
        });
    }

    /// <inheritdoc />
    public SessionResult AddOrTouch(SessionRegistryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Id == Guid.Empty)
        {
            return SessionResult.Fail(SessionResultCode.InvalidArgument, "A registry entry needs a session id.");
        }

        if (!SessionJson.TryNormalizeFolder(entry.Path, out var path, out var error))
        {
            return SessionResult.Fail(SessionResultCode.InvalidArgument, error!);
        }

        var normalized = entry with { Path = path, IsFolderAvailable = true };
        lock (_gate)
        {
            if (!TryEnsureLoaded(out var loadFailure))
            {
                return loadFailure!;
            }

            var updated = _entries!
                .Where(e => e.Id != normalized.Id && !string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase))
                .Append(normalized)
                .ToList();
            return Commit(updated);
        }
    }

    /// <inheritdoc />
    public SessionResult Remove(Guid id)
    {
        lock (_gate)
        {
            if (!TryEnsureLoaded(out var loadFailure))
            {
                return loadFailure!;
            }

            if (!_entries!.Any(e => e.Id == id))
            {
                return SessionResult.Fail(SessionResultCode.NotInRegistry, "That session is not in the list.");
            }

            return Commit(_entries!.Where(e => e.Id != id).ToList());
        }
    }

    /// <inheritdoc />
    public SessionResult<SessionRegistryEntry> Relocate(Guid id, string newFolderPath)
    {
        // Read the candidate folder outside the lock (it may be slow media); re-check the entry under it.
        var read = _store.Read(newFolderPath);
        if (!read.Success)
        {
            return SessionResult<SessionRegistryEntry>.Fail(read.Code, read.Message!);
        }

        var session = read.Value!;
        if (session.Id != id)
        {
            return SessionResult<SessionRegistryEntry>.Fail(
                SessionResultCode.IdMismatch,
                $"'{session.FolderPath}' holds a different session (\"{session.Name}\"), not the one being located.");
        }

        lock (_gate)
        {
            if (!TryEnsureLoaded(out var loadFailure))
            {
                return SessionResult<SessionRegistryEntry>.Fail(loadFailure!.Code, loadFailure.Message!);
            }

            var existing = _entries!.FirstOrDefault(e => e.Id == id);
            if (existing is null)
            {
                return SessionResult<SessionRegistryEntry>.Fail(SessionResultCode.NotInRegistry, "That session is not in the list.");
            }

            var relocated = existing with { Path = session.FolderPath, Name = session.Name, IsFolderAvailable = true };
            var updated = _entries!
                .Where(e => e.Id != id && !string.Equals(e.Path, relocated.Path, StringComparison.OrdinalIgnoreCase))
                .Append(relocated)
                .ToList();
            var commit = Commit(updated);
            return commit.Success
                ? SessionResult<SessionRegistryEntry>.Ok(relocated)
                : SessionResult<SessionRegistryEntry>.Fail(commit.Code, commit.Message!);
        }
    }

    // ---- internals (all called under _gate) -----------------------------------------------------------------

    private SessionResult Commit(List<SessionRegistryEntry> updated)
    {
        var dto = new RegistryFileDto
        {
            Schema = Math.Max(_schema, CurrentSchemaVersion),
            Sessions = updated
                .OrderByDescending(static e => e.LastOpenedAt)
                .Select(static e => new RegistryEntryDto { Id = e.Id, Path = e.Path, Name = e.Name, LastOpenedAt = e.LastOpenedAt })
                .ToList(),
            Extra = _extra
        };

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            SessionJson.WriteAtomically(_filePath, JsonSerializer.Serialize(dto, SessionJson.Options));
        }
        catch (Exception ex) when (SessionJson.IsOrdinaryIoFailure(ex))
        {
            return SessionResult.Fail(SessionJson.CodeFor(ex), $"Could not save the session list: {ex.Message}");
        }

        _entries = updated;
        _loadedStamp = CurrentStamp();
        return SessionResult.Ok();
    }

    /// <summary>Loads the file once. A corrupt file is moved aside and the list starts empty (never crashes
    /// startup). A file that exists but cannot be read right now (locked, access denied) is not cached and not
    /// overwritten: reads return an empty list and writes fail, so a transient lock can never wipe the list.</summary>
    private bool TryEnsureLoaded(out SessionResult? failure)
    {
        failure = null;
        var stamp = CurrentStamp();
        if (_entries is not null && stamp == _loadedStamp)
        {
            return true;
        }

        _entries = null;
        _loadWarning = null;
        string json;
        try
        {
            if (!File.Exists(_filePath))
            {
                _entries = [];
                _loadedStamp = null;
                return true;
            }

            json = File.ReadAllText(_filePath, SessionJson.Utf8NoBom);
        }
        catch (Exception ex) when (SessionJson.IsOrdinaryIoFailure(ex))
        {
            _loadWarning = $"The session list could not be read: {ex.Message}";
            failure = SessionResult.Fail(SessionJson.CodeFor(ex), _loadWarning);
            return false;
        }

        RegistryFileDto? dto = null;
        string? parseError = null;
        try
        {
            dto = JsonSerializer.Deserialize<RegistryFileDto>(json, SessionJson.Options);
            if (dto is null)
            {
                parseError = "the file is empty";
            }
        }
        catch (JsonException ex)
        {
            parseError = ex.Message;
        }

        if (parseError is not null)
        {
            try
            {
                var movedTo = SessionJson.MoveAsideCorrupt(_filePath, _timeProvider.GetLocalNow());
                _loadWarning = $"The session list was damaged ({parseError}); it was kept as '{Path.GetFileName(movedTo)}' and a new, empty list was started.";
            }
            catch (Exception ex) when (SessionJson.IsOrdinaryIoFailure(ex))
            {
                _loadWarning = $"The session list was damaged ({parseError}) and could not be moved aside: {ex.Message}";
                failure = SessionResult.Fail(SessionJson.CodeFor(ex), _loadWarning);
                return false;
            }

            _entries = [];
            _loadedStamp = CurrentStamp();
            return true;
        }

        var entries = new List<SessionRegistryEntry>();
        var skipped = 0;
        foreach (var item in dto!.Sessions ?? [])
        {
            if (item?.Id is not { } id || id == Guid.Empty
                || !SessionJson.TryNormalizeFolder(item.Path, out var path, out _)
                || entries.Any(e => e.Id == id))
            {
                skipped++;
                continue;
            }

            entries.Add(new SessionRegistryEntry
            {
                Id = id,
                Path = path,
                Name = string.IsNullOrWhiteSpace(item.Name) ? Path.GetFileName(path) : item.Name,
                LastOpenedAt = item.LastOpenedAt ?? DateTimeOffset.MinValue
            });
        }

        if (skipped > 0)
        {
            _loadWarning = $"{skipped} invalid or duplicate entr{(skipped == 1 ? "y was" : "ies were")} skipped in the session list.";
        }

        _schema = Math.Max(dto.Schema, CurrentSchemaVersion);
        _extra = dto.Extra is { Count: > 0 } ? dto.Extra : null;
        _entries = entries;
        _loadedStamp = stamp;
        return true;
    }

    /// <summary>The registry file's last-write time (UTC), or null when it does not exist or cannot be inspected.</summary>
    private DateTime? CurrentStamp()
    {
        try
        {
            return File.Exists(_filePath) ? File.GetLastWriteTimeUtc(_filePath) : null;
        }
        catch (Exception ex) when (SessionJson.IsOrdinaryIoFailure(ex))
        {
            return _loadedStamp;
        }
    }

    private static bool FolderExists(string path)
    {
        try
        {
            return Directory.Exists(path);
        }
        catch (Exception ex) when (SessionJson.IsOrdinaryIoFailure(ex))
        {
            return false;
        }
    }
}
