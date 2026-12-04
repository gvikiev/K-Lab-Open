using Pentax.Pslr.Models;
using PentaxK200D.Camera.Services;

namespace PentaxK200D.Camera.Tests;

/// <summary>
/// Roadmap A4 / 4.1: <c>CameraStatus.PendingBuffers</c> is the popcount of the status dump's buffer mask - a
/// count of occupied slots, never a free-space figure.
/// </summary>
public class PendingBuffersTests
{
    [Theory]
    [InlineData(0x0000u, 0)]
    [InlineData(0x0001u, 1)]
    [InlineData(0x0005u, 2)]
    [InlineData(0x8001u, 2)]
    [InlineData(0xFFFFu, 16)]
    public void CountPendingBuffers_CountsSetBits(uint mask, int expected)
    {
        Assert.Equal(expected, PentaxPslrCameraService.CountPendingBuffers(mask));
    }

    [Theory]
    [InlineData((byte)0x00, (byte)0x00, 0)]
    [InlineData((byte)0x00, (byte)0x01, 1)]
    [InlineData((byte)0x00, (byte)0x07, 3)]
    [InlineData((byte)0x80, (byte)0x01, 2)]
    public void ToCore_MapsTheStatusDumpBufferMask(byte high, byte low, int expected)
    {
        var profile = new K200DProfile();
        var dump = new byte[profile.StatusBufferSize];
        dump[0x16] = high; // K200D buffer mask: big-endian UInt16 at 0x16
        dump[0x17] = low;

        var status = PentaxPslrCameraService.ToCore(profile.ParseStatus(dump));

        Assert.Equal(expected, status.PendingBuffers);
        Assert.Null(status.FreeShotsRemaining); // still not reported - never derived from the mask
    }

    // Field run 1 Dec 2026: the line logged at the start of a shot and after a refused press names the buffer mask first, from the dump.
    [Fact]
    public void DescribeShotState_NamesTheBufferMaskAndHasNoPathsOrSerials()
    {
        var profile = new K200DProfile();
        var dump = new byte[profile.StatusBufferSize];
        dump[0x17] = 0x03; // two frames waiting in the camera, the state of the refused presses at 23:08

        var text = PentaxPslrCameraService.DescribeShotState(PentaxPslrCameraService.ToCore(profile.ParseStatus(dump), null, dump));

        Assert.StartsWith("buffer mask 0x3 (2 pending), dial ", text);
        Assert.Contains("AF mode ", text);
        Assert.Contains("focused AF point ", text);
        Assert.DoesNotContain("\\", text);
    }

    // 18 Nov 2026 UX audit 4.1: the buffer import walks the same bits, lowest first.
    [Fact]
    public void BuffersInMask_ListsSetBitsLowestFirst()
    {
        Assert.Empty(PentaxPslrCameraService.BuffersInMask(0));
        Assert.Equal([0, 2, 15], PentaxPslrCameraService.BuffersInMask(0x8005));
    }

    [Fact]
    public void ImportFormatOrder_PutsAPreferredRawFirstAndJpegAlwaysLast()
    {
        Assert.Equal(
            // Review 20 Nov 2026: RAW before JPEG even when the session shoots JPEG - a JPEG request for a stranded RAW frame
            // may succeed with its preview, and the RAW would then be deleted from the camera.
            [PentaxK200D.Core.Models.CaptureFileFormat.Pef, PentaxK200D.Core.Models.CaptureFileFormat.Dng, PentaxK200D.Core.Models.CaptureFileFormat.Jpeg],
            PentaxPslrCameraService.ImportFormatOrder(PentaxK200D.Core.Models.CaptureFileFormat.Jpeg));
        Assert.Equal(
            [PentaxK200D.Core.Models.CaptureFileFormat.Dng, PentaxK200D.Core.Models.CaptureFileFormat.Pef, PentaxK200D.Core.Models.CaptureFileFormat.Jpeg],
            PentaxPslrCameraService.ImportFormatOrder(PentaxK200D.Core.Models.CaptureFileFormat.Dng));
    }
}
