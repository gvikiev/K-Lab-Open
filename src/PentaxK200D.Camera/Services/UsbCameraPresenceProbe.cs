using System.Runtime.Versioning;
using Pentax.Pslr.Transport;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Services;

/// <summary>Camera link (24 Nov 2026): the real passive check - <see cref="WindowsScsiTransport.IsPentaxVolumePresent"/>, run in
/// the app's own process at normal rights (no camera helper, no UAC prompt, nothing sent to the camera). An unexpected Win32
/// failure counts as "could not tell".</summary>
[SupportedOSPlatform("windows")]
public sealed class UsbCameraPresenceProbe : ICameraPresenceProbe
{
    public bool? IsCameraVolumePresent()
    {
        try
        {
            return WindowsScsiTransport.IsPentaxVolumePresent();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
