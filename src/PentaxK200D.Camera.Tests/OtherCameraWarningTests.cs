using PentaxK200D.Camera.Services;

namespace PentaxK200D.Camera.Tests;

/// <summary>FR v1.0 FR-CON-07 (21 Nov 2026): one camera at a time - a second Pentax volume is named, with the one in use.</summary>
public sealed class OtherCameraWarningTests
{
    [Fact]
    public void A_single_camera_needs_no_warning() =>
        Assert.Null(PentaxPslrCameraService.OtherCameraWarning('E', []));

    [Fact]
    public void A_second_camera_is_named_with_the_drive_in_use()
    {
        var warning = PentaxPslrCameraService.OtherCameraWarning('E', ['G']);

        Assert.NotNull(warning);
        Assert.Contains("G:", warning, StringComparison.Ordinal);
        Assert.Contains("uses the one on E:", warning, StringComparison.Ordinal);
    }
}
