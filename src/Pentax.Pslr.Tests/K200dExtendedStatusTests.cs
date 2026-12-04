using System.Buffers.Binary;
using Pentax.Pslr.Models;

namespace Pentax.Pslr.Tests;

/// <summary>Field-findings block 2.1: the status fields the K200D carries beyond pkTriggerCord's parser (TRACE 21 Nov 2026).
/// Synthetic dumps with the field run's values - the real sweep dumps are local logs, not in the repository.</summary>
public class K200dExtendedStatusTests
{
    private static byte[] Dump(uint wb = 0, uint metering = 0, uint flash = 0, uint colorSpace = 0)
    {
        var raw = new byte[408];
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(0x06C, 4), wb);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(0x0B4, 4), metering);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(0x020, 4), flash);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(0x098, 4), colorSpace);
        return raw;
    }

    [Fact]
    public void EachFieldIsReadFromItsOwnOffset()
    {
        var status = K200dExtendedStatus.Parse(Dump(wb: 7, metering: 2, flash: 8, colorSpace: 1))!;

        Assert.Equal(7u, status.WhiteBalanceMode);     // Tungsten
        Assert.Equal(2u, status.AeMeteringMode);       // spot
        Assert.Equal(8u, status.FlashMode);            // wireless
        Assert.Equal(1u, status.ColorSpace);           // AdobeRGB
    }

    [Fact]
    public void AShortDumpIsNoReading() => Assert.Null(K200dExtendedStatus.Parse(new byte[100]));

    [Fact]
    public void ThePortedParserIsUnchangedByTheExtraFields()
    {
        // PslrStatus stays one-to-one with ipslr_status_parse_k200d: the extra fields do not leak into it.
        var plain = new K200DProfile().ParseStatus(Dump());
        var withFields = new K200DProfile().ParseStatus(Dump(wb: 9, metering: 1, flash: 4, colorSpace: 1));

        Assert.Equal(plain, withFields);
    }
}
