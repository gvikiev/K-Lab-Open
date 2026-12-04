namespace Pentax.Pslr.Diagnostics;

/// <summary>
/// A coarse battery level, as the K200D's own LCD panel shows it (4 bars/empty - user manual p.40). Not yet
/// wired to anything real: pkTriggerCord's K200D status parser doesn't decode a battery field at all (see
/// <see cref="K200dBatteryLayout"/>), so this only becomes meaningful once a real offset is found by dumping
/// and diffing the status buffer across battery states (roadmap 4.1, <see cref="StatusBufferAnalyzer"/>).
/// </summary>
public enum BatteryLevel
{
    /// <summary>The raw byte was read but doesn't match any entry in <see cref="K200dBatteryLayout.LevelMap"/> -
    /// distinct from "couldn't read anything at all" (<see cref="K200dBatteryDecoder.Decode"/> returning
    /// null), since this means the offset is probably right but this particular value hasn't been mapped yet.</summary>
    Unknown,
    Empty,
    Low,
    Medium,
    High,
    Full
}
