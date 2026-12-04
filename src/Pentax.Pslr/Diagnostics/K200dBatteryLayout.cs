namespace Pentax.Pslr.Diagnostics;

/// <summary>
/// Where (if anywhere) a battery level lives in the K200D's 408-byte status dump, and how to read it once
/// found. Deliberately separate from <see cref="Models.K200DProfile"/>/<see cref="Models.PslrStatus"/>: those
/// two only ever expose fields pkTriggerCord's own K200D parser actually populates (<c>PslrStatus</c>'s doc
/// comment is explicit that battery voltages are omitted rather than exposed as always-zero). Since battery stage 3a
/// (21 Nov 2026) the raw voltage-like bytes are known (<see cref="RestOffset"/>/<see cref="LoadOffset"/>, read by
/// <see cref="K200dBatteryDecoder.ReadRaw"/>); no level byte exists, so <see cref="LevelOffset"/> stays null and a level
/// will come from calibrated thresholds on <see cref="RestOffset"/> (stage 3b), not from a lookup. This exists so the research tooling (<see cref="StatusBufferAnalyzer"/>, the Diagnostics console's
/// dump/diff menu) and <see cref="K200dBatteryDecoder"/> have somewhere to read a candidate offset from once
/// one is found on real hardware - filling in <see cref="LevelOffset"/>/<see cref="LevelMap"/> is meant to be
/// the only change needed at that point, with no other code to restructure.
/// </summary>
public static class K200dBatteryLayout
{
    /// <summary>Must match <c>K200DProfile.StatusBufferSize</c> - duplicated here rather than referenced
    /// because this type intentionally has no dependency on the confirmed protocol profile.</summary>
    public const int StatusBufferSize = 408;

    /// <summary>
    /// Battery stage 3a (21 Nov 2026): the byte that behaves like the cells' voltage at rest. Found on a real K200D by
    /// dumping the status across a full discharge of one set of NiMH cells (TRACE, Diagnostics menu 13): 0x9D (157) with
    /// freshly charged cells, 0x84 (132) with the LCD showing half, about 0x79 (121) just before the body switched off;
    /// it falls under load and recovers after a rest, and nothing else in the dump moved with the battery. Raw units -
    /// about 0.035 V per count if 157 is 4 fresh NiMH cells (INFERENCE). ⚠ Hardware-unverified beyond that one set of
    /// cells: alkaline/lithium cells and a second body may read differently.
    /// </summary>
    public const int RestOffset = 0x168;

    /// <summary>Battery stage 3a: the byte next to <see cref="RestOffset"/>, always lower (0x84 with fresh cells, 0x6F at
    /// half, about 0x65 before switch-off) and quicker to drop and recover - read as the voltage under load, like the
    /// "noload vs load" pair pkTriggerCord reads on newer bodies (INFERENCE). ⚠ Hardware-unverified like
    /// <see cref="RestOffset"/>.</summary>
    public const int LoadOffset = 0x169;

    /// <summary>Byte offset of the battery level field within the 408-byte status dump, or null while it's
    /// still unknown. Set this (and <see cref="LevelMap"/>) once a candidate offset is confirmed on real
    /// hardware (roadmap 4.1, stage 2) - see <see cref="StatusBufferAnalyzer.Candidates"/>.</summary>
    public static int? LevelOffset { get; set; }

    /// <summary>Raw byte value at <see cref="LevelOffset"/> -&gt; <see cref="BatteryLevel"/>. Empty until real
    /// values are confirmed; a raw value with no entry here decodes to <see cref="BatteryLevel.Unknown"/>
    /// rather than throwing or silently picking a default.</summary>
    public static IReadOnlyDictionary<byte, BatteryLevel> LevelMap { get; set; } =
        new Dictionary<byte, BatteryLevel>();
}
