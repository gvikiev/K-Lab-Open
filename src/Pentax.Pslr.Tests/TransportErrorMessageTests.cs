using Pentax.Pslr.Transport;

namespace Pentax.Pslr.Tests;

/// <summary>
/// Roadmap A3 / 4.2: Win32 error 5 from the transport becomes an actionable "run as Administrator" message,
/// while every other failure keeps its previous wording.
/// </summary>
public class TransportErrorMessageTests
{
    [Fact]
    public void PassThroughFailure_AccessDenied_AsksForAdministrator()
    {
        var message = WindowsScsiTransport.PassThroughFailureMessage(5);

        Assert.Equal(WindowsScsiTransport.AccessDeniedMessage, message);
        Assert.StartsWith("Access denied to the camera", message);
        Assert.Contains("Windows error 5", message);
        // Release audit 27.11.2026 B1: the app runs at normal rights; the camera helper is what needs elevation.
        Assert.Contains("The camera helper needs administrator rights - accept the Windows prompt", message);
        Assert.DoesNotContain("Run K-Lab as Administrator", message);
    }

    [Theory]
    [InlineData(1)]   // ERROR_INVALID_FUNCTION
    [InlineData(31)]  // ERROR_GEN_FAILURE
    public void PassThroughFailure_OtherErrors_KeepTheGenericMessage(int error)
    {
        var message = WindowsScsiTransport.PassThroughFailureMessage(error);

        Assert.NotEqual(WindowsScsiTransport.AccessDeniedMessage, message);
        Assert.StartsWith($"SCSI pass-through failed (Win32 error {error}).", message);
    }

    [Theory]
    [InlineData(433)]  // ERROR_NO_SUCH_DEVICE - the pulled cable of the 1 Dec 2026 field run
    [InlineData(1167)] // ERROR_DEVICE_NOT_CONNECTED
    public void PassThroughFailure_DeviceGone_SaysDisconnected_NotAdministrator(int error)
    {
        var message = WindowsScsiTransport.PassThroughFailureMessage(error);

        Assert.Equal($"SCSI pass-through failed (Win32 error {error}). The camera was disconnected.", message);
    }

    [Fact]
    public void CameraNotFound_WithoutPentaxAccessDenied_KeepsTheConnectionGuidance()
    {
        var message = WindowsScsiTransport.CameraNotFoundMessage(accessDeniedOnPentaxVolume: false);

        Assert.StartsWith("No Pentax camera found.", message);
        Assert.Contains("USB Connection = PC", message);
        Assert.Contains("not PTP", message);
        Assert.DoesNotContain("Administrator", message);
    }

    [Fact]
    public void CameraInPtpMode_NamesPbAndPc_AndKeepsTheNotFoundPrefix()
    {
        var message = WindowsScsiTransport.CameraInPtpModeMessage;

        Assert.StartsWith("No Pentax camera found.", message);
        Assert.Contains("PictBridge (PTP) mode", message);
        Assert.Contains("Pb", message);
        Assert.Contains("USB Connection = PC", message);
    }

    [Theory]
    [InlineData("USB\\ROOT_HUB30\\4&1\0USB\\VID_0A17&PID_0105\\ABC\0\0", true)]
    [InlineData("USB\\vid_0a17&pid_0105\\ABC\0\0", true)]
    [InlineData("USB\\VID_046D&PID_C52B\\123\0USB\\VID_8087&PID_0A2B\\9\0\0", false)]
    [InlineData("", false)]
    public void ContainsPentaxDeviceId_FindsTheVendorInTheIdList(string multiSz, bool expected) =>
        Assert.Equal(expected, WindowsScsiTransport.ContainsPentaxDeviceId(multiSz));

    [Fact]
    public void CameraNotFound_WhenThePentaxVolumeIsOpenElsewhere_SaysWhichProgramsToClose()
    {
        // FR v1.0 FR-CON-06 (21 Nov 2026): Windows error 32 on the camera's own volume - another program holds it.
        var message = WindowsScsiTransport.CameraNotFoundMessage(PentaxVolumeOpenFailure.InUse);

        Assert.StartsWith("The camera's drive is in use by another program", message);
        Assert.Contains("Windows error 32", message);
        Assert.DoesNotContain("Administrator", message);
    }

    [Fact]
    public void CameraNotFound_WhenThePentaxVolumeWasDenied_AsksForAdministrator()
    {
        Assert.Equal(
            WindowsScsiTransport.AccessDeniedMessage,
            WindowsScsiTransport.CameraNotFoundMessage(accessDeniedOnPentaxVolume: true));
    }
}
