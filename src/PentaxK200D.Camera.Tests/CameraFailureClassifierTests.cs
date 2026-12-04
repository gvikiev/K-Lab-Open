using PentaxK200D.Camera.Services;

namespace PentaxK200D.Camera.Tests;

/// <summary>
/// photo-sessions stage 3a / §6.1: only "camera not found" and transport failures are a lost link; a refusal of one
/// command (S1 = 0x81-0x83), a timeout, access denied or bad input is not. The samples are the literal messages
/// Pentax.Pslr's WindowsScsiTransport / PslrSession and PentaxPslrCameraService produce today.
/// </summary>
public class CameraFailureClassifierTests
{
    [Theory]
    [InlineData("No Pentax camera found. Check that it's connected, powered on, and set to USB Connection = PC (Mass Storage) in the camera's Set-up menu - not PTP.")]
    [InlineData("SCSI pass-through failed (Win32 error 1167). This usually means the process isn't running with administrator rights, or the camera was disconnected.")]
    [InlineData("SCSI pass-through failed (Win32 error 31). This usually means the process isn't running with administrator rights, or the camera was disconnected.")]
    [InlineData("SCSI command failed with status 0x02 (sense: 700006000000000A00000000290000000000).")]
    [InlineData("Short SCSI transfer: expected 456 bytes, the device returned 0.")]
    [InlineData("  no pentax camera found.  ")]
    public void TransportAndNotFoundFailures_AreLinkLost(string message) =>
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(message));

    [Fact]
    public void TheHelperProcessDyingMidCall_IsALostLink() =>   // audit 29 Nov 2026 K4: during Bulb it must carry the shutter warning
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(PentaxK200D.Camera.Broker.CameraBrokerClient.BrokerLostMessage));

    [Fact]
    public void TheCameraVolumeVanishingDuringBulb_IsALostLink() =>
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(PentaxPslrCameraService.BulbDeviceLostMessage));

    [Theory]
    [InlineData("Camera rejected the command: CommandRejected (S1=0x82).")]
    [InlineData("Camera rejected command set shutter speed: S1=0x83.")]
    [InlineData("Camera rejected command set ISO: S1=0x81.")]
    [InlineData("Shutter fired, but no new buffer became occupied (camera may have rejected the shot).")]
    public void CameraRefusals_AreNotALostLink(string message) =>
        Assert.Equal(CameraFailureKind.Refused, CameraFailureClassifier.Classify(message));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Cancelled or timed out.")]
    [InlineData("Transport is not connected. Call ConnectAsync first.")]
    [InlineData("Timed out waiting for a result from the camera.")]
    [InlineData("Timed out waiting for the camera to confirm the command (status stuck at 0x01).")]
    [InlineData("Access denied to the camera (Windows error 5). The camera helper needs administrator rights - accept the Windows prompt (SCSI pass-through requires elevation).")]
    [InlineData("Invalid ISO '3200' (expected 100-1600).")]
    [InlineData("Downloaded the image but could not save it to 'D:\\Photos': The disk is full.")]
    [InlineData("Downloaded 1234 bytes failed the Pef signature check; the frame was left in the camera buffer rather than saved.")]
    [InlineData("Connected camera id 0x12345 does not match the configured profile 'K200D' (expected 0x12DB8).")]
    [InlineData("The camera's exposure-mode dial is on B (Bulb), but no Bulb duration was requested.")]
    public void EverythingElse_IsOther(string? message) =>
        Assert.Equal(CameraFailureKind.Other, CameraFailureClassifier.Classify(message));
}
