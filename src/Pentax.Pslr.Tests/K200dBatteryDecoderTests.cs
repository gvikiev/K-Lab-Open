using Pentax.Pslr.Diagnostics;

namespace Pentax.Pslr.Tests;

public class K200dBatteryDecoderTests : IDisposable
{
    // K200dBatteryLayout is static/mutable by design (roadmap 4.1 stage 2 fills it in with one edit) - save
    // and restore it around each test so tests can't leak state into each other or into a real run.
    private readonly int? _originalOffset = K200dBatteryLayout.LevelOffset;
    private readonly IReadOnlyDictionary<byte, BatteryLevel> _originalMap = K200dBatteryLayout.LevelMap;

    public void Dispose()
    {
        K200dBatteryLayout.LevelOffset = _originalOffset;
        K200dBatteryLayout.LevelMap = _originalMap;
    }

    [Fact]
    public void Decode_BufferShorterThanStatusSize_IsNull()
    {
        K200dBatteryLayout.LevelOffset = 10;
        Assert.Null(K200dBatteryDecoder.Decode(new byte[10]));
    }

    [Fact]
    public void Decode_OffsetNotSet_IsNull()
    {
        K200dBatteryLayout.LevelOffset = null;
        Assert.Null(K200dBatteryDecoder.Decode(new byte[K200dBatteryLayout.StatusBufferSize]));
    }

    [Fact]
    public void Decode_OffsetBeyondBufferLength_IsNull()
    {
        K200dBatteryLayout.LevelOffset = 500;
        Assert.Null(K200dBatteryDecoder.Decode(new byte[K200dBatteryLayout.StatusBufferSize]));
    }

    [Fact]
    public void Decode_KnownRawValue_ReturnsMappedLevel()
    {
        var buffer = new byte[K200dBatteryLayout.StatusBufferSize];
        buffer[0x90] = 0x03;
        K200dBatteryLayout.LevelOffset = 0x90;
        K200dBatteryLayout.LevelMap = new Dictionary<byte, BatteryLevel> { [0x03] = BatteryLevel.High };

        Assert.Equal(BatteryLevel.High, K200dBatteryDecoder.Decode(buffer));
    }

    [Fact]
    public void Decode_UnmappedRawValue_IsUnknownNotNull()
    {
        var buffer = new byte[K200dBatteryLayout.StatusBufferSize];
        buffer[0x90] = 0xFF;
        K200dBatteryLayout.LevelOffset = 0x90;
        K200dBatteryLayout.LevelMap = new Dictionary<byte, BatteryLevel> { [0x03] = BatteryLevel.High };

        Assert.Equal(BatteryLevel.Unknown, K200dBatteryDecoder.Decode(buffer));
    }
}
