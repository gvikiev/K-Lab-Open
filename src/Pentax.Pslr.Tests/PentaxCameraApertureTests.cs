using Pentax.Pslr.Commands;
using Pentax.Pslr.Models;

namespace Pentax.Pslr.Tests;

/// <summary>
/// The one place this port departs from pslr.c on a setting write: aperture goes inside the [00 09] wrap.
/// A real K200D ignores the unwrapped command while answering OK (30 Nov 2026).
/// </summary>
public class PentaxCameraApertureTests
{
    [Fact]
    public async Task SetApertureAsync_IsWrappedInDspTaskWakeUp()
    {
        var transport = new FakeCameraTransport();
        // One status reply per fire-and-forget step: [00 09](1), [18 17], [00 09](2).
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0, 0x00]);
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0, 0x00]);
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0, 0x00]);

        await using var camera = new PentaxCamera(transport, new K200DProfile());
        await camera.SetApertureAsync(56, 10, CancellationToken.None);

        // SendCommand CDBs are F0 24 <group> <number>; argument writes are F0 4F.
        var commands = transport.Writes.Where(w => w.Cdb[1] == 0x24).Select(w => (w.Cdb[2], w.Cdb[3]));
        Assert.Equal([((byte)0x00, (byte)0x09), ((byte)0x18, (byte)0x17), ((byte)0x00, (byte)0x09)], commands);

        var arguments = transport.Writes.Where(w => w.Cdb[1] == 0x4F).Select(w => Convert.ToHexString(w.Data));
        Assert.Equal(["00000001", "000000380000000A00000000", "00000002"], arguments);
    }
}
