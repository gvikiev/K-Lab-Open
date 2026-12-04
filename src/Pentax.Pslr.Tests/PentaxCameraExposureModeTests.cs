using Pentax.Pslr.Commands;
using Pentax.Pslr.Models;

namespace Pentax.Pslr.Tests;

/// <summary>
/// Covers the exposure-mode-numbering conversion quirk (pslr.c's exposure_mode_conversion(), undocumented
/// in pentax_scsi_protocol.md): cameras with <see cref="ICameraProfile.NeedsExposureModeConversion"/> must
/// receive the compact GUI numbering on the wire, not the full status-dump numbering. This is exactly the
/// kind of thing a direct port catches and a clean-room reimplementation could easily miss.
/// </summary>
public class PentaxCameraExposureModeTests
{
    [Theory]
    [InlineData(PslrExposureMode.Green, PslrGuiExposureMode.Green)]
    [InlineData(PslrExposureMode.P, PslrGuiExposureMode.P)]
    [InlineData(PslrExposureMode.Sv, PslrGuiExposureMode.Sv)]
    [InlineData(PslrExposureMode.Tv, PslrGuiExposureMode.Tv)]
    [InlineData(PslrExposureMode.Av, PslrGuiExposureMode.Av)]
    [InlineData(PslrExposureMode.AvOffAuto, PslrGuiExposureMode.Av)]
    [InlineData(PslrExposureMode.TAv, PslrGuiExposureMode.TAv)]
    [InlineData(PslrExposureMode.M, PslrGuiExposureMode.M)]
    [InlineData(PslrExposureMode.MOffAuto, PslrGuiExposureMode.M)]
    [InlineData(PslrExposureMode.B, PslrGuiExposureMode.B)]
    [InlineData(PslrExposureMode.BOffAuto, PslrGuiExposureMode.B)]
    [InlineData(PslrExposureMode.X, PslrGuiExposureMode.X)]
    public async Task SetExposureModeAsync_SendsCompactGuiNumbering_ForK200D(PslrExposureMode mode, PslrGuiExposureMode expectedWireValue)
    {
        var transport = new FakeCameraTransport();
        // One status reply per fire-and-forget step: [00 09](1), [18 01], [00 09](2).
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0, 0x00]);
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0, 0x00]);
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0, 0x00]);

        await using var camera = new PentaxCamera(transport, new K200DProfile());
        await camera.SetExposureModeAsync(mode, CancellationToken.None);

        // The [18 01] call's argument write is 8 bytes: big-endian [1, wireValue].
        var argumentWrite = transport.Writes.Single(w => w.Data.Length == 8 && w.Data[3] == 1);
        var expected = new byte[] { 0, 0, 0, 1, 0, 0, 0, (byte)expectedWireValue };
        Assert.Equal(expected, argumentWrite.Data);
    }
}
