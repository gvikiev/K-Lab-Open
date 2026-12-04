using Pentax.Pslr.Commands;
using Pentax.Pslr.Models;
using Pentax.Pslr.Protocol;

namespace Pentax.Pslr.Tests;

/// <summary>
/// Covers the buffer-segment-chain integrity checks added for audit P0-3: a download must never silently
/// hand back a partial image, whether that's because the segment-info chain never reported its "last block"
/// marker, or because it reported one immediately with no data chunks at all.
/// </summary>
public class PentaxCameraDownloadTests
{
    private static readonly ICameraProfile Profile = new K200DProfile();

    /// <summary>One `[02 01] Select Buffer` fire-and-forget outcome: S1 != 0x01 so the poll resolves on the
    /// first read.</summary>
    private static void EnqueueSelectBufferOutcome(FakeCameraTransport transport) =>
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0x00, 0x00]);

    /// <summary>One `[04 00] Get Buffer Segment Info` round-trip: an 8-byte "ready, 16 bytes, success" status
    /// word followed by the 16-byte payload itself (A=0, b=<paramref name="b"/>, addr=0, length=0 - K200D is
    /// big-endian).</summary>
    private static void EnqueueSegmentInfo(FakeCameraTransport transport, uint b)
    {
        transport.EnqueueRead([16, 0, 0, 0, 0, 0, 0x01, 0x00]);
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0, (byte)b, 0, 0, 0, 0, 0, 0, 0, 0]);
    }

    /// <summary>A data chunk (b = 3) of the given address and length.</summary>
    private static void EnqueueDataChunk(FakeCameraTransport transport, uint address, uint length)
    {
        transport.EnqueueRead([16, 0, 0, 0, 0, 0, 0x01, 0x00]);
        var payload = new byte[16];
        payload[7] = 3;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(8, 4), address);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(12, 4), length);
        transport.EnqueueRead(payload);
    }

    /// <summary>One `[04 01] Next Buffer Segment` fire-and-forget outcome.</summary>
    private static void EnqueueNextSegmentOutcome(FakeCameraTransport transport) =>
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0x00, 0x00]);

    [Fact]
    public async Task DownloadBufferAsync_Throws_WhenSegmentChainNeverTerminates()
    {
        var transport = new FakeCameraTransport();
        EnqueueSelectBufferOutcome(transport);

        // b=1 ("more to come") on every one of the MaxSegmentBlocks (9) attempts - the chain's "last block"
        // marker (b==2) never shows up, so this must refuse to return whatever it did collect rather than
        // silently handing back a partial image.
        for (var i = 0; i < 9; i++)
        {
            EnqueueSegmentInfo(transport, b: 1);
            EnqueueNextSegmentOutcome(transport);
        }

        await using var camera = new PentaxCamera(transport, Profile);

        var ex = await Assert.ThrowsAsync<PentaxProtocolException>(
            () => camera.DownloadBufferAsync(0, PslrBufferType.JpegMax, 10, CancellationToken.None));
        Assert.Contains("did not terminate", ex.Message);
    }

    [Theory]
    [InlineData(0x0000_1000u, 0xFFFF_FFFFu)]   // gigabytes from a desynced chain
    [InlineData(0xFFFF_F000u, 0x0001_0000u)]   // address + length overflows the address space
    [InlineData(0x0000_1000u, 0u)]             // a chunk of no length
    public async Task DownloadBufferAsync_Refuses_ImpossibleSegmentLengths_BeforeAllocating(uint address, uint length)
    {
        var transport = new FakeCameraTransport();
        EnqueueSelectBufferOutcome(transport);
        EnqueueDataChunk(transport, address, length);
        EnqueueNextSegmentOutcome(transport);
        EnqueueSegmentInfo(transport, b: 2);
        EnqueueNextSegmentOutcome(transport);

        await using var camera = new PentaxCamera(transport, Profile);

        await Assert.ThrowsAsync<PentaxProtocolException>(
            () => camera.DownloadBufferAsync(0, PslrBufferType.JpegMax, 10, CancellationToken.None));
    }

    [Fact]
    public async Task DownloadBufferAsync_Throws_WhenChainTerminatesWithNoDataSegments()
    {
        var transport = new FakeCameraTransport();
        EnqueueSelectBufferOutcome(transport);

        // b=2 ("last block") on the very first attempt, with no b==3 "data chunk" entries ever seen - an
        // empty image, which must be refused just as loudly as a never-terminated chain.
        EnqueueSegmentInfo(transport, b: 2);
        EnqueueNextSegmentOutcome(transport);

        await using var camera = new PentaxCamera(transport, Profile);

        var ex = await Assert.ThrowsAsync<PentaxProtocolException>(
            () => camera.DownloadBufferAsync(0, PslrBufferType.JpegMax, 10, CancellationToken.None));
        Assert.Contains("no data segments", ex.Message);
    }
}
