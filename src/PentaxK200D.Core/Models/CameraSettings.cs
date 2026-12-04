namespace PentaxK200D.Core.Models;

/// <summary>
/// Reserved for a future, separate "settings" read distinct from <see cref="CameraStatus"/> - the native
/// backend doesn't need one today (the K200D's full status dump already carries every setting it exposes),
/// so <see cref="PentaxK200D.Core.Services.ICameraService.GetSettingsAsync"/> currently returns a stub.
/// </summary>
public sealed class CameraSettings
{
    public string? ExposureMode { get; init; }
    public string? ShutterSpeed { get; init; }
    public string? Aperture { get; init; }
    public string? Iso { get; init; }
    public string? DriveMode { get; init; }
    public string? FlashMode { get; init; }
    public string? WhiteBalance { get; init; }
    public string? AfMode { get; init; }
    public string? AeMetering { get; init; }
    public string? ExposureCompensation { get; init; }
    public string? FlashExposureCompensation { get; init; }

    public IReadOnlyDictionary<string, string> RawFields { get; init; } = new Dictionary<string, string>();
    public string RawText { get; init; } = string.Empty;
}
