namespace PentaxK200D.Core.Services;

/// <summary>
/// Camera link (owner decision 24 Nov 2026): the passive check of whether the camera's USB Mass Storage volume is there, used
/// while Session is hidden (Review, Rules) so the camera itself is never asked (RV-S3). No command is sent to the camera and no
/// elevation is needed. Safe to call from any thread; it may block briefly (a few volume queries), so call it off the UI thread.
/// </summary>
public interface ICameraPresenceProbe
{
    /// <summary>True: a volume identifies as the camera. False: none does. Null: it could not be told (a removable volume did not
    /// answer the identity query).</summary>
    bool? IsCameraVolumePresent();
}
