using System.Text.Json.Nodes;

namespace PentaxK200D.Core.Models.Sessions;

/// <summary>
/// A photo session: a user-chosen folder plus its <c>session.json</c> index (photo-sessions design §3, §4.2 /
/// stage 1). The files in the folder are the source of truth; this record never lists frames.
/// <para>
/// <see cref="FolderPath"/> is where the session was read from or created in. It is not stored in
/// <c>session.json</c> (the file is inside that folder), so a session folder can be moved and still opens.
/// </para>
/// </summary>
public sealed record PhotoSession
{
    /// <summary>The current <c>schema</c> value written by this version.</summary>
    public const int CurrentSchemaVersion = 1;

    public required Guid Id { get; init; }

    public required string Name { get; init; }

    /// <summary>Full path of the session folder (no trailing separator).</summary>
    public required string FolderPath { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset LastOpenedAt { get; init; }

    /// <summary>Camera model/firmware the session was created with. Never a serial number (AGENTS.md; design
    /// §4.2). Null when unknown, e.g. for a session recovered from a folder.</summary>
    public SessionCameraInfo? Camera { get; init; }

    public SessionOptions Options { get; init; } = new();

    /// <summary>A paused interval run (design D4/D11), or null when there is none.</summary>
    public PausedIntervalState? Interval { get; init; }

    public string Notes { get; init; } = string.Empty;

    /// <summary>The <c>schema</c> value read from disk. A file from a newer version keeps its number on save
    /// rather than being silently downgraded.</summary>
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Top-level <c>session.json</c> fields this version does not know, kept verbatim and written
    /// back on save (design §4.2). Null when there are none.</summary>
    public JsonObject? ExtensionData { get; init; }
}

/// <summary>Camera identification stored with a session (design §4.2). Model and firmware only - never a
/// serial number.</summary>
public sealed record SessionCameraInfo
{
    public string? Model { get; init; }

    public string? Firmware { get; init; }

    /// <summary>Unknown fields of the <c>camera</c> object, preserved on save. Null when there are none.</summary>
    public JsonObject? ExtensionData { get; init; }
}
