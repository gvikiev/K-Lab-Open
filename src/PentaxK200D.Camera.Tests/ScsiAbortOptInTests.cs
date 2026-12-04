using PentaxK200D.Camera.Services;

namespace PentaxK200D.Camera.Tests;

/// <summary>Release audit 27.11.2026 C1: the mid-transfer SCSI abort is off unless the field run asks for it with
/// <c>K200D_SCSI_ABORT_ON_CANCEL=1</c>.</summary>
public class ScsiAbortOptInTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("yes", false)]
    [InlineData("1", true)]
    [InlineData(" 1 ", true)]
    public void OnlyTheFieldRunSwitchTurnsTheAbortOn(string? value, bool expected)
    {
        Assert.Equal(expected, PentaxPslrCameraService.AbortExchangeOnCancel(name => name == "K200D_SCSI_ABORT_ON_CANCEL" ? value : null));
    }
}
