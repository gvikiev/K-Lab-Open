using PentaxK200D.Core.Models;

namespace PentaxK200D.Core.Services;

public interface ICameraService
{
    /// <summary>Raised for every camera operation attempted, for the diagnostics log in the UI.</summary>
    event EventHandler<CameraLogEntry>? LogEmitted;

    Task<CameraStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<CameraSettings> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task<CaptureResult> CaptureAsync(CaptureRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ends the host-timed Bulb exposure of the <see cref="CaptureAsync"/> call in flight now, as if its
    /// <see cref="CaptureRequest.BulbDuration"/> had been shorter: the shutter is closed and the frame is still
    /// downloaded and saved. Safe to call from any thread while that capture runs (it does not wait for the
    /// camera). Returns false when no Bulb exposure is in progress.
    /// </summary>
    bool EndBulbExposureEarly();

    /// <summary>Applies every non-null field of <paramref name="update"/> in one connect/disconnect session
    /// (audit P1-3) - replaces what used to be one <c>SetXxxAsync</c> call (and one session) per field.
    /// <see cref="CameraSettingsUpdate.IsEmpty"/> update is a same-session status refresh with nothing changed.</summary>
    Task<CameraSettingsResult> ApplySettingsAsync(CameraSettingsUpdate update, CancellationToken cancellationToken = default);

    Task<bool> SetDriveModeAsync(DriveMode mode, CancellationToken cancellationToken = default);

    Task<bool> SetFlashModeAsync(FlashMode mode, CancellationToken cancellationToken = default);

    Task<bool> SetWhiteBalanceAsync(WhiteBalanceMode mode, CancellationToken cancellationToken = default);

    Task<bool> SetAutoFocusModeAsync(AutoFocusMode mode, CancellationToken cancellationToken = default);

    Task<bool> SetAeMeteringAsync(AeMetering mode, CancellationToken cancellationToken = default);

    Task<bool> SetColorSpaceAsync(ColorSpace colorSpace, CancellationToken cancellationToken = default);

    Task<bool> SetAfPointSelectAsync(AutoFocusPointSelect mode, CancellationToken cancellationToken = default);

    /// <summary>Selects one specific AF point. Only meaningful once <see cref="SetAfPointSelectAsync"/> is set
    /// to <see cref="AutoFocusPointSelect.Select"/> - callers typically set both together.</summary>
    Task<bool> SetAfPointAsync(AfPoint point, CancellationToken cancellationToken = default);

    /// <summary>Resets exposure compensation/Tv/Av back to the camera's defaults, same as the body's green button.</summary>
    Task<bool> PressGreenButtonAsync(CancellationToken cancellationToken = default);

    /// <summary>Half-press: drives the AF motor without taking a shot, same as resting a finger on the
    /// shutter button. A one-shot command, not a stateful press-and-hold - there is no corresponding
    /// "release".</summary>
    Task<bool> TriggerAutoFocusAsync(CancellationToken cancellationToken = default);

    Task<bool> SetAeLockAsync(bool locked, CancellationToken cancellationToken = default);

    Task<bool> PressDustRemovalAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 18 Nov 2026 UX audit 4.1: downloads every frame the buffer mask lists, one at a time - download, signature
    /// check, write, and only then delete that buffer - in one session. A frame that fails any step stays in the
    /// camera. ⚠ Hardware-unverified (I-05).
    /// </summary>
    Task<ImportResult> ImportPendingFramesAsync(ImportRequest request, CancellationToken cancellationToken = default);
}
