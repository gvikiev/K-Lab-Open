using System.Text.Json;
using PentaxK200D.Core.Models.Analysis;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Models.Sessions;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Sessions;

/// <summary>
/// File-system implementation of <see cref="ISessionStore"/> (photo-sessions design §4.1, §4.2, §5.1, §8 /
/// stage 1). Plain <c>System.IO</c> + <c>System.Text.Json</c>, no WPF. The folder's files are the source of
/// truth and <c>session.json</c> is only an index (§4.1): this class never opens, rewrites or renames a frame
/// file, and never stores a camera serial number.
/// </summary>
public sealed class SessionStore : ISessionStore
{
    private readonly TimeProvider _timeProvider;

    // Serializes session.json writes made through this instance (it is a DI singleton), so two concurrent
    // saves of the same session never race on the shared ".part" file.
    private readonly object _writeGate = new();

    public SessionStore(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public SessionResult<PhotoSession> Create(string folderPath, string name, SessionOptions options, SessionCameraInfo? camera = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!SessionJson.TryNormalizeFolder(folderPath, out var folder, out var error))
        {
            return SessionResult<PhotoSession>.Fail(SessionResultCode.InvalidArgument, error!);
        }

        try
        {
            Directory.CreateDirectory(folder);

            var sessionFile = SessionFilePath(folder);
            if (File.Exists(sessionFile))
            {
                return SessionResult<PhotoSession>.Fail(
                    SessionResultCode.AlreadyASession,
                    $"'{folder}' is already a photo session (it has {SessionFolderLayout.SessionFileName}). Open it instead.");
            }

            var now = Now();
            var session = new PhotoSession
            {
                Id = Guid.NewGuid(),
                Name = string.IsNullOrWhiteSpace(name) ? NameFromFolder(folder) : name.Trim(),
                FolderPath = folder,
                CreatedAt = now,
                LastOpenedAt = now,
                Camera = camera,
                Options = options
            };

            // Existing files in a non-empty folder are left exactly as they are (design D12 / §5.1).
            lock (_writeGate)
            {
                SessionJson.WriteAtomically(sessionFile, Serialize(session));
            }

            var warnings = new List<string>();
            EnsureCacheFolder(folder, warnings);
            return SessionResult<PhotoSession>.Ok(session, warnings);
        }
        catch (Exception ex) when (SessionJson.IsOrdinaryIoFailure(ex))
        {
            return SessionResult<PhotoSession>.Fail(SessionJson.CodeFor(ex), $"Could not create a session in '{folder}': {ex.Message}");
        }
    }

    /// <inheritdoc />
    public SessionResult<PhotoSession> Read(string folderPath)
    {
        if (!SessionJson.TryNormalizeFolder(folderPath, out var folder, out var error))
        {
            return SessionResult<PhotoSession>.Fail(SessionResultCode.InvalidArgument, error!);
        }

        return ReadNormalized(folder);
    }

    /// <inheritdoc />
    public SessionOpenResult Open(string folderPath)
    {
        var read = Read(folderPath);
        if (!read.Success)
        {
            return SessionOpenResult.Failed(read.Code, read.Message!);
        }

        return Touch(read.Value!, read.Warnings, SessionResultCode.Ok, corruptBackupPath: null);
    }

    /// <inheritdoc />
    public SessionOpenResult OpenOrRecover(string folderPath)
    {
        if (!SessionJson.TryNormalizeFolder(folderPath, out var folder, out var error))
        {
            return SessionOpenResult.Failed(SessionResultCode.InvalidArgument, error!);
        }

        var read = ReadNormalized(folder);
        if (read.Success)
        {
            return Touch(read.Value!, read.Warnings, SessionResultCode.Ok, corruptBackupPath: null);
        }

        if (read.Code is not (SessionResultCode.NotASession or SessionResultCode.CorruptSessionFile))
        {
            return SessionOpenResult.Failed(read.Code, read.Message!);
        }

        return Recover(folder, read);
    }

    /// <inheritdoc />
    public SessionResult Save(PhotoSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!SessionJson.TryNormalizeFolder(session.FolderPath, out var folder, out var error))
        {
            return SessionResult.Fail(SessionResultCode.InvalidArgument, error!);
        }

        try
        {
            if (!Directory.Exists(folder))
            {
                return SessionResult.Fail(SessionResultCode.FolderNotFound, $"The session folder '{folder}' does not exist.");
            }

            lock (_writeGate)
            {
                SessionJson.WriteAtomically(SessionFilePath(folder), Serialize(session));
            }

            return SessionResult.Ok();
        }
        catch (Exception ex) when (SessionJson.IsOrdinaryIoFailure(ex))
        {
            return SessionResult.Fail(SessionJson.CodeFor(ex), $"Could not save {SessionFolderLayout.SessionFileName} in '{folder}': {ex.Message}");
        }
    }

    /// <inheritdoc />
    public SessionResult<IReadOnlyList<SessionFrame>> EnumerateFrames(string folderPath) => ScanFolder(folderPath, testShots: false);

    /// <inheritdoc />
    public SessionResult<IReadOnlyList<SessionFrame>> EnumerateTestShots(string folderPath) => ScanFolder(folderPath, testShots: true);

    /// <inheritdoc />
    public SessionSummary GetSummary(string folderPath)
    {
        var frames = EnumerateFrames(folderPath);
        if (!frames.Success)
        {
            return new SessionSummary
            {
                FolderPath = folderPath,
                IsFolderAvailable = false,
                Message = frames.Message
            };
        }

        var testShots = EnumerateTestShots(folderPath);
        var testList = testShots.Success ? testShots.Value! : [];
        var frameList = frames.Value!;

        return new SessionSummary
        {
            FolderPath = folderPath,
            IsFolderAvailable = true,
            FrameCount = frameList.Count,
            TestShotCount = testList.Count,
            NewestFrame = frameList.Count > 0 ? frameList[0] : null,
            TotalBytes = frameList.Sum(static f => f.TotalBytes) + testList.Sum(static f => f.TotalBytes),
            Message = testShots.Success ? null : testShots.Message
        };
    }

    // ---- internals ------------------------------------------------------------------------------------------

    private SessionResult<IReadOnlyList<SessionFrame>> ScanFolder(string folderPath, bool testShots)
    {
        if (!SessionJson.TryNormalizeFolder(folderPath, out var folder, out var error))
        {
            return SessionResult<IReadOnlyList<SessionFrame>>.Fail(SessionResultCode.InvalidArgument, error!);
        }

        try
        {
            if (!Directory.Exists(folder))
            {
                return SessionResult<IReadOnlyList<SessionFrame>>.Fail(SessionResultCode.FolderNotFound, $"The folder '{folder}' does not exist.");
            }

            var directory = testShots ? Path.Combine(folder, SessionFolderLayout.TestShotFolderName) : folder;
            if (testShots && !Directory.Exists(directory))
            {
                return SessionResult<IReadOnlyList<SessionFrame>>.Ok([]);
            }

            return SessionResult<IReadOnlyList<SessionFrame>>.Ok(SessionFrameScanner.Scan(directory, testShots));
        }
        catch (Exception ex) when (SessionJson.IsOrdinaryIoFailure(ex))
        {
            return SessionResult<IReadOnlyList<SessionFrame>>.Fail(SessionJson.CodeFor(ex), $"Could not list the files in '{folder}': {ex.Message}");
        }
    }

    private SessionResult<PhotoSession> ReadNormalized(string folder)
    {
        string json;
        try
        {
            if (!Directory.Exists(folder))
            {
                return SessionResult<PhotoSession>.Fail(SessionResultCode.FolderNotFound, $"The folder '{folder}' does not exist.");
            }

            var sessionFile = SessionFilePath(folder);
            if (!File.Exists(sessionFile))
            {
                return SessionResult<PhotoSession>.Fail(SessionResultCode.NotASession, $"'{folder}' has no {SessionFolderLayout.SessionFileName}.");
            }

            json = SessionJson.ReadShared(sessionFile);
        }
        catch (Exception ex) when (SessionJson.IsOrdinaryIoFailure(ex))
        {
            return SessionResult<PhotoSession>.Fail(SessionJson.CodeFor(ex), $"Could not read {SessionFolderLayout.SessionFileName} in '{folder}': {ex.Message}");
        }

        SessionFileDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<SessionFileDto>(json, SessionJson.Options);
        }
        catch (JsonException ex)
        {
            return SessionResult<PhotoSession>.Fail(SessionResultCode.CorruptSessionFile, $"{SessionFolderLayout.SessionFileName} in '{folder}' is not valid: {ex.Message}");
        }

        if ((dto?.Id is null || dto.Id == Guid.Empty) && dto?.Schema > PhotoSession.CurrentSchemaVersion)
        {
            // Review 20 Nov 2026: a newer version's file this one cannot identify is left alone - recovering would move it
            // aside and give the session a new id.
            return SessionResult<PhotoSession>.Fail(SessionResultCode.NewerVersion,
                $"{SessionFolderLayout.SessionFileName} in '{folder}' was written by a newer version of the app (schema {dto.Schema}); open it with that version.");
        }

        if (dto?.Id is not { } id || id == Guid.Empty)
        {
            return SessionResult<PhotoSession>.Fail(SessionResultCode.CorruptSessionFile, $"{SessionFolderLayout.SessionFileName} in '{folder}' has no session id.");
        }

        var warnings = new List<string>();
        if (dto.Schema > PhotoSession.CurrentSchemaVersion)
        {
            warnings.Add($"{SessionFolderLayout.SessionFileName} was written by a newer version (schema {dto.Schema}); fields this version does not know are kept as they are.");
        }

        var now = Now();
        var createdAt = dto.CreatedAt ?? dto.LastOpenedAt ?? now;
        var session = new PhotoSession
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(dto.Name) ? NameFromFolder(folder) : dto.Name,
            FolderPath = folder,
            CreatedAt = createdAt,
            LastOpenedAt = dto.LastOpenedAt ?? createdAt,
            Camera = dto.Camera is null ? null : new SessionCameraInfo
            {
                Model = dto.Camera.Model,
                Firmware = dto.Camera.Firmware,
                ExtensionData = SessionJson.ToJsonObject(dto.Camera.Extra)
            },
            Options = ToOptions(dto.Options, warnings),
            Interval = ToInterval(dto.Interval, warnings),
            Notes = dto.Notes ?? string.Empty,
            SchemaVersion = Math.Max(dto.Schema, PhotoSession.CurrentSchemaVersion),
            ExtensionData = SessionJson.ToJsonObject(dto.Extra)
        };

        return SessionResult<PhotoSession>.Ok(session, warnings);
    }

    private SessionOpenResult Touch(PhotoSession session, IReadOnlyList<string> readWarnings, SessionResultCode code, string? corruptBackupPath)
    {
        var touched = session with { LastOpenedAt = Now() };
        var warnings = new List<string>(readWarnings);
        var save = Save(touched);
        if (!save.Success)
        {
            // A read-only medium (DVD, write-protected card) is still a perfectly good session to review.
            warnings.Add($"The session was opened, but its last-opened time could not be saved: {save.Message}");
        }

        return new SessionOpenResult { Code = code, Value = touched, Warnings = warnings, CorruptFileBackupPath = corruptBackupPath };
    }

    /// <summary>Design §4.1 / D12: rebuild a session from the folder's files.</summary>
    private SessionOpenResult Recover(string folder, SessionResult<PhotoSession> failedRead)
    {
        var now = Now();
        var warnings = new List<string>();
        string? corruptBackupPath = null;
        try
        {
            if (failedRead.Code == SessionResultCode.CorruptSessionFile)
            {
                corruptBackupPath = SessionJson.MoveAsideCorrupt(SessionFilePath(folder), now);
                warnings.Add($"{SessionFolderLayout.SessionFileName} was damaged and has been kept as '{Path.GetFileName(corruptBackupPath)}'. The session was rebuilt from the files in the folder.");
            }

            var session = new PhotoSession
            {
                Id = Guid.NewGuid(),
                Name = NameFromFolder(folder),
                FolderPath = folder,
                CreatedAt = RecoveredCreatedAt(folder),
                LastOpenedAt = now,
                Options = new SessionOptions()
            };

            lock (_writeGate)
            {
                SessionJson.WriteAtomically(SessionFilePath(folder), Serialize(session));
            }

            EnsureCacheFolder(folder, warnings);
            return new SessionOpenResult
            {
                Code = SessionResultCode.Recovered,
                Value = session,
                Warnings = warnings,
                CorruptFileBackupPath = corruptBackupPath
            };
        }
        catch (Exception ex) when (SessionJson.IsOrdinaryIoFailure(ex))
        {
            return new SessionOpenResult
            {
                Code = SessionJson.CodeFor(ex),
                Message = $"Could not open '{folder}' as a session: {ex.Message}",
                CorruptFileBackupPath = corruptBackupPath
            };
        }
    }

    /// <summary>Earliest frame file time (frames keep their capture-time last-write time when copied), else the
    /// folder's own creation time.</summary>
    private DateTimeOffset RecoveredCreatedAt(string folder)
    {
        var frames = SessionFrameScanner.Scan(folder, isTestShot: false);
        var utc = frames.Count > 0
            ? frames.Min(static f => f.FileTimeUtc)
            : new DateTimeOffset(Directory.GetCreationTimeUtc(folder), TimeSpan.Zero);
        return SessionJson.TruncateToSeconds(TimeZoneInfo.ConvertTime(utc, _timeProvider.LocalTimeZone));
    }

    private static SessionOptions ToOptions(SessionOptionsDto? dto, List<string> warnings)
    {
        var defaults = new SessionOptions();
        if (dto is null)
        {
            return defaults;
        }

        var fileFormat = defaults.FileFormat;
        if (!string.IsNullOrWhiteSpace(dto.FileFormat))
        {
            if (Enum.TryParse<CaptureFileFormat>(dto.FileFormat, ignoreCase: true, out var parsed)
                && Enum.IsDefined(parsed)
                && !int.TryParse(dto.FileFormat, out _))
            {
                fileFormat = parsed;
            }
            else
            {
                warnings.Add($"Unknown file format '{dto.FileFormat}' in session options; using {defaults.FileFormat}.");
            }
        }

        PentaxK200D.Core.Models.Analysis.AdviceGenre? adviceGenre = null;
        if (!string.IsNullOrWhiteSpace(dto.AdviceGenre))
        {
            if (Enum.TryParse<PentaxK200D.Core.Models.Analysis.AdviceGenre>(dto.AdviceGenre, ignoreCase: true, out var genre)
                && Enum.IsDefined(genre)
                && !int.TryParse(dto.AdviceGenre, out _))
            {
                adviceGenre = genre;
            }
            else
            {
                warnings.Add($"Unknown advice genre '{dto.AdviceGenre}' in session options; using the Settings default.");
            }
        }

        // Rules R6: an older session.json has no intent; one this version does not know means none, with a warning. A list (a newer
        // version's set of tags) gives its first known name (R6 review I3).
        PentaxK200D.Core.Models.Analysis.ShootIntent? intent = null;
        if (dto.Intent is { } intentJson && intentJson.ValueKind != JsonValueKind.Null)
        {
            var names = intentJson.ValueKind switch
            {
                JsonValueKind.String => [intentJson.GetString() ?? string.Empty],
                JsonValueKind.Array => intentJson.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString() ?? string.Empty).ToList(),
                _ => new List<string>()
            };
            intent = names.Select(ParseIntent).FirstOrDefault(i => i is not null);
            if (intent is null && !(intentJson.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(intentJson.GetString())))
            {
                warnings.Add($"Unknown shoot intent {intentJson.GetRawText()} in session options; no intent is used.");
            }
        }

        return new SessionOptions
        {
            NamePrefix = dto.NamePrefix ?? defaults.NamePrefix,
            PlayCaptureSound = dto.PlayCaptureSound ?? defaults.PlayCaptureSound,
            AutoOpenInExternalApp = dto.AutoOpenInExternalApp ?? defaults.AutoOpenInExternalApp,
            KeepTestShots = dto.KeepTestShots ?? defaults.KeepTestShots,
            FileFormat = fileFormat,
            SaveJpegCompanion = dto.SaveJpegCompanion ?? defaults.SaveJpegCompanion,
            AnalysisRegion = ToRegion(dto.AnalysisRegion, warnings),
            ShutterDelaySeconds = Math.Clamp(dto.ShutterDelaySeconds ?? defaults.ShutterDelaySeconds, 0, 60),
            IsoBracket = dto.IsoBracket ?? defaults.IsoBracket,
            AdviceGenre = adviceGenre,
            Intent = intent,
            StylePackId = string.IsNullOrWhiteSpace(dto.StylePackId) ? null : dto.StylePackId.Trim(),
            ExtensionData = SessionJson.ToJsonObject(dto.Extra)
        };
    }

    /// <summary>Rules R6: one intent name; a number or a comma list (which <see cref="Enum.TryParse{TEnum}(string, bool, out TEnum)"/> would
    /// read as flags) is not a name (R6 review M4).</summary>
    private static PentaxK200D.Core.Models.Analysis.ShootIntent? ParseIntent(string name) =>
        !string.IsNullOrWhiteSpace(name) && !name.Contains(',', StringComparison.Ordinal) && !int.TryParse(name, out _)
        && Enum.TryParse<PentaxK200D.Core.Models.Analysis.ShootIntent>(name, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : null;

    /// <summary>Plan 3: the stored subject region, validated like a freshly drawn one; anything else is no region.</summary>
    private static RegionOfInterest? ToRegion(JsonElement? element, List<string> warnings)
    {
        if (element is not { ValueKind: JsonValueKind.Object } value)
        {
            if (element is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined })
            {
                warnings.Add("The stored analysis region is not an object; it was ignored.");
            }

            return null;
        }

        static double? Number(JsonElement obj, string name) =>
            obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : null;

        var region = Number(value, "x") is { } x && Number(value, "y") is { } y
                     && Number(value, "width") is { } w && Number(value, "height") is { } h
            ? RegionOfInterest.TryCreate(x, y, w, h, RegionSource.User)
            : null;
        if (region is null)
        {
            warnings.Add("The stored analysis region is incomplete or too small; it was ignored.");
        }

        return region;
    }

    private static PausedIntervalState? ToInterval(PausedIntervalDto? dto, List<string> warnings)
    {
        if (dto is null)
        {
            return null;
        }

        if (dto.IntervalSeconds is not { } seconds || seconds <= 0 || dto.FramesTaken is not { } taken || taken < 0 || dto.PausedAt is not { } pausedAt)
        {
            warnings.Add("The saved paused interval run is incomplete and was ignored.");
            return null;
        }

        return new PausedIntervalState
        {
            IntervalSeconds = seconds,
            TotalFrames = dto.TotalFrames,
            FramesTaken = taken,
            NextFrameNumber = dto.NextFrameNumber,
            PausedAt = pausedAt,
            StopAt = dto.StopAt,
            BracketOffsets = dto.BracketOffsets,
            BulbLadder = dto.BulbLadder,
            IsoBracket = dto.IsoBracket,
            PauseOnAttention = dto.PauseOnAttention ?? false,
            WasRunning = dto.WasRunning ?? false,
            ExtensionData = SessionJson.ToJsonObject(dto.Extra)
        };
    }

    internal static string Serialize(PhotoSession session)
    {
        var dto = new SessionFileDto
        {
            Schema = Math.Max(session.SchemaVersion, PhotoSession.CurrentSchemaVersion),
            Id = session.Id,
            Name = session.Name,
            CreatedAt = session.CreatedAt,
            LastOpenedAt = session.LastOpenedAt,
            Camera = session.Camera is null ? null : new SessionCameraDto
            {
                Model = session.Camera.Model,
                Firmware = session.Camera.Firmware,
                Extra = SessionJson.ToExtensionData(session.Camera.ExtensionData)
            },
            Options = new SessionOptionsDto
            {
                NamePrefix = session.Options.NamePrefix,
                PlayCaptureSound = session.Options.PlayCaptureSound,
                AutoOpenInExternalApp = session.Options.AutoOpenInExternalApp,
                KeepTestShots = session.Options.KeepTestShots,
                FileFormat = session.Options.FileFormat.ToString(),
                SaveJpegCompanion = session.Options.SaveJpegCompanion,
                AnalysisRegion = session.Options.AnalysisRegion is { } region
                    ? JsonSerializer.SerializeToElement(new { x = region.X, y = region.Y, width = region.Width, height = region.Height })
                    : null,
                ShutterDelaySeconds = session.Options.ShutterDelaySeconds,
                IsoBracket = session.Options.IsoBracket,
                AdviceGenre = session.Options.AdviceGenre?.ToString(),
                Intent = session.Options.Intent is { } shootIntent ? JsonSerializer.SerializeToElement(shootIntent.ToString()) : null,
                StylePackId = session.Options.StylePackId,
                Extra = SessionJson.ToExtensionData(session.Options.ExtensionData)
            },
            Interval = session.Interval is null ? null : new PausedIntervalDto
            {
                IntervalSeconds = session.Interval.IntervalSeconds,
                TotalFrames = session.Interval.TotalFrames,
                FramesTaken = session.Interval.FramesTaken,
                NextFrameNumber = session.Interval.NextFrameNumber,
                PausedAt = session.Interval.PausedAt,
                StopAt = session.Interval.StopAt,
                BracketOffsets = session.Interval.BracketOffsets,
                BulbLadder = session.Interval.BulbLadder,
                IsoBracket = session.Interval.IsoBracket,
                PauseOnAttention = session.Interval.PauseOnAttention ? true : null,
                WasRunning = session.Interval.WasRunning ? true : null,
                Extra = SessionJson.ToExtensionData(session.Interval.ExtensionData)
            },
            Notes = session.Notes ?? string.Empty,
            Extra = SessionJson.ToExtensionData(session.ExtensionData)
        };

        return JsonSerializer.Serialize(dto, SessionJson.Options);
    }

    /// <summary>Creates the hidden <c>.k200d</c> cache folder (design §4.1, §4.4). Failing to hide or create
    /// it never fails the session: the cache is disposable.</summary>
    private static void EnsureCacheFolder(string folder, List<string> warnings)
    {
        try
        {
            var cache = Directory.CreateDirectory(Path.Combine(folder, SessionFolderLayout.CacheFolderName));
            if ((cache.Attributes & FileAttributes.Hidden) == 0)
            {
                cache.Attributes |= FileAttributes.Hidden;
            }
        }
        catch (Exception ex) when (SessionJson.IsOrdinaryIoFailure(ex))
        {
            warnings.Add($"Could not create the {SessionFolderLayout.CacheFolderName} cache folder: {ex.Message}");
        }
    }

    private DateTimeOffset Now() => SessionJson.TruncateToSeconds(_timeProvider.GetLocalNow());

    private static string SessionFilePath(string folder) => Path.Combine(folder, SessionFolderLayout.SessionFileName);

    private static string NameFromFolder(string folder)
    {
        var name = Path.GetFileName(folder);
        return string.IsNullOrWhiteSpace(name) ? "Session" : name;
    }
}
