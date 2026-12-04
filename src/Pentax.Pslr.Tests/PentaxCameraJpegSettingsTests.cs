using Pentax.Pslr.Commands;
using Pentax.Pslr.Models;

namespace Pentax.Pslr.Tests;

/// <summary>
/// Research 2 Dec 2026 (docs/testing/jpeg-settings-research-02dec2026.md): the bytes the JPEG quality / resolution / saturation /
/// sharpness / contrast / hue setters put on the wire. ⚠ Hardware-unverified - these pin what pkTriggerCord's source says, not what a
/// K200D accepts; Diagnostics menu 17 is the check on the body.
/// </summary>
public class PentaxCameraJpegSettingsTests
{
    private static FakeCameraTransport Replies(int steps)
    {
        var transport = new FakeCameraTransport();
        for (var i = 0; i < steps; i++)
        {
            transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0, 0x00]);
        }

        return transport;
    }

    private static (byte Group, byte Number)[] Commands(FakeCameraTransport t) =>
        t.Writes.Where(w => w.Cdb[1] == 0x24).Select(w => (w.Cdb[2], w.Cdb[3])).ToArray();

    private static string[] Arguments(FakeCameraTransport t) =>
        t.Writes.Where(w => w.Cdb[1] == 0x4F).Select(w => Convert.ToHexString(w.Data)).ToArray();

    [Fact]
    public async Task Quality_IsWrappedAndSendsOneRawValue()
    {
        var transport = Replies(3);
        await using var camera = new PentaxCamera(transport, new K200DProfile());

        await camera.SetJpegQualityRawAsync(1);

        Assert.Equal([((byte)0x00, (byte)0x09), ((byte)0x18, (byte)0x13), ((byte)0x00, (byte)0x09)], Commands(transport));
        Assert.Equal(["00000001", "000000010000000100000000", "00000002"], Arguments(transport));
    }

    [Fact]
    public async Task Resolution_IsWrappedAndSendsTheTableIndex()
    {
        var transport = Replies(3);
        await using var camera = new PentaxCamera(transport, new K200DProfile());

        await camera.SetJpegResolutionIndexAsync(2);

        Assert.Equal([((byte)0x00, (byte)0x09), ((byte)0x18, (byte)0x14), ((byte)0x00, (byte)0x09)], Commands(transport));
        Assert.Equal(["00000001", "000000010000000200000000", "00000002"], Arguments(transport));
    }

    [Theory]
    [InlineData(0x20, "Saturation")]
    [InlineData(0x21, "Sharpness")]
    [InlineData(0x22, "Contrast")]
    [InlineData(0x25, "Hue")]
    public async Task TheFourProperties_AreAPlainWriteByDefaultAndWrappedOnRequest(byte subcommand, string which)
    {
        Task<byte> Send(PentaxCamera c, bool wrap) => which switch
        {
            "Saturation" => c.SetJpegSaturationRawAsync(5, wrap),
            "Sharpness" => c.SetJpegSharpnessRawAsync(5, wrap),
            "Contrast" => c.SetJpegContrastRawAsync(5, wrap),
            _ => c.SetJpegHueRawAsync(5, wrap)
        };

        var plain = Replies(1);
        await using (var camera = new PentaxCamera(plain, new K200DProfile()))
        {
            await Send(camera, false);
        }

        Assert.Equal([((byte)0x18, subcommand)], Commands(plain));
        Assert.Equal(["000000000000000500000000"], Arguments(plain));

        var wrapped = Replies(3);
        await using (var camera = new PentaxCamera(wrapped, new K200DProfile()))
        {
            await Send(camera, true);
        }

        Assert.Equal([((byte)0x00, (byte)0x09), ((byte)0x18, subcommand), ((byte)0x00, (byte)0x09)], Commands(wrapped));
    }
}
