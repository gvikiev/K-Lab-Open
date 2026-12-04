namespace Pentax.Pslr.Transport;

/// <summary>
/// Optional transport capability (review 21 Nov 2026): whether the opened camera is still attached, answered by
/// Windows alone, without sending the camera anything. Used during a Bulb exposure, when the camera must not be sent
/// commands but a pulled cable should still be noticed before the host-timed wait ends.
/// </summary>
public interface IDevicePresence
{
    /// <summary>True while the camera's volume is still mounted, false once it is gone, null when unknown (not
    /// connected, or the transport cannot tell).</summary>
    bool? IsDevicePresent();
}
