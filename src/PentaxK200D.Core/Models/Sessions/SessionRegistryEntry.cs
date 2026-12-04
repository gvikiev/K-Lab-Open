namespace PentaxK200D.Core.Models.Sessions;

/// <summary>
/// One known session in the registry <c>%AppData%\PentaxK200D\sessions.json</c> (photo-sessions design §4.3 /
/// stage 1). Only id, path, name and last-opened time are stored; everything else is read from the session's
/// own <c>session.json</c> when the list is shown.
/// </summary>
public sealed record SessionRegistryEntry
{
    public required Guid Id { get; init; }

    /// <summary>Full path of the session folder.</summary>
    public required string Path { get; init; }

    public required string Name { get; init; }

    public required DateTimeOffset LastOpenedAt { get; init; }

    /// <summary>False when the folder was missing at the time the list was read (disk unplugged, folder moved
    /// or deleted). Computed on read, never stored; such entries stay in the registry until the user chooses
    /// "Locate..." or "Remove from list" (design §4.3).</summary>
    public bool IsFolderAvailable { get; init; } = true;
}
