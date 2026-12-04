namespace Pentax.Pslr.Diagnostics;

/// <summary>The K200D's two raw battery bytes - uncalibrated counts, not volts or a level (battery stage 3a).</summary>
/// <param name="Rest">At rest (<see cref="K200dBatteryLayout.RestOffset"/>).</param>
/// <param name="Load">Under load (<see cref="K200dBatteryLayout.LoadOffset"/>).</param>
public readonly record struct K200dBatteryReading(byte Rest, byte Load);

/// <summary>Decodes a <see cref="BatteryLevel"/> out of a raw K200D status dump, using whatever
/// <see cref="K200dBatteryLayout"/> currently knows: the raw rest/load bytes (<see cref="ReadRaw"/>, stage 3a); no level
/// byte (<see cref="Decode"/> returns null while <see cref="K200dBatteryLayout.LevelOffset"/> is unset).</summary>
public static class K200dBatteryDecoder
{
    /// <summary>Battery stage 3a: the two raw battery bytes (<see cref="K200dBatteryLayout.RestOffset"/>,
    /// <see cref="K200dBatteryLayout.LoadOffset"/>), uncalibrated. Null when the buffer is missing or too short, or both bytes
    /// are 0 (no reading - never a "flat battery").</summary>
    public static K200dBatteryReading? ReadRaw(ReadOnlySpan<byte> statusBuffer)
    {
        if (statusBuffer.Length < K200dBatteryLayout.StatusBufferSize)
        {
            return null;
        }

        var rest = statusBuffer[K200dBatteryLayout.RestOffset];
        var load = statusBuffer[K200dBatteryLayout.LoadOffset];
        return rest == 0 && load == 0 ? null : new K200dBatteryReading(rest, load);
    }

    /// <summary>Null when the buffer is missing/too short, or <see cref="K200dBatteryLayout.LevelOffset"/>
    /// hasn't been set yet - both mean "nothing to report", not an error. Once an offset is set, a raw byte
    /// not present in <see cref="K200dBatteryLayout.LevelMap"/> decodes to <see cref="BatteryLevel.Unknown"/>
    /// rather than null, since at that point something *was* read - it just doesn't match a known value yet.</summary>
    public static BatteryLevel? Decode(ReadOnlySpan<byte> statusBuffer)
    {
        if (statusBuffer.Length < K200dBatteryLayout.StatusBufferSize)
        {
            return null;
        }

        if (K200dBatteryLayout.LevelOffset is not int offset || offset < 0 || offset >= statusBuffer.Length)
        {
            return null;
        }

        var raw = statusBuffer[offset];
        return K200dBatteryLayout.LevelMap.TryGetValue(raw, out var level) ? level : BatteryLevel.Unknown;
    }
}
