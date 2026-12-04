using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Services;

/// <summary>
/// Minimal file-format sanity check run on downloaded buffer bytes before they're saved and the camera-side
/// buffer is deleted (audit P0-3). Deliberately conservative: a failed check here means "this definitely
/// isn't a valid file of the requested format", not "this file is pixel-perfect" - a corrupted-but-correctly-
/// bracketed JPEG still passes.
/// </summary>
internal static class ImageSignature
{
    /// <summary>True if <paramref name="bytes"/> starts with the format's expected magic. For JPEG, also
    /// checks for the EOI marker at the end, but only as a <paramref name="warning"/> (not a hard failure) -
    /// trailing padding after EOI is plausible and unconfirmed without a real camera to check against.</summary>
    public static bool IsValid(CaptureFileFormat format, byte[] bytes, out string? warning)
    {
        warning = null;

        switch (format)
        {
            case CaptureFileFormat.Pef or CaptureFileFormat.Dng:
                // Both are TIFF-based containers: "II*\0" (little-endian) or "MM\0*" (big-endian) header.
                if (bytes.Length < 4)
                {
                    return false;
                }

                var isLittleEndianTiff = bytes[0] == 0x49 && bytes[1] == 0x49 && bytes[2] == 0x2A && bytes[3] == 0x00;
                var isBigEndianTiff = bytes[0] == 0x4D && bytes[1] == 0x4D && bytes[2] == 0x00 && bytes[3] == 0x2A;
                return isLittleEndianTiff || isBigEndianTiff;

            default: // Jpeg
                if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8)
                {
                    return false;
                }

                if (bytes[^2] != 0xFF || bytes[^1] != 0xD9)
                {
                    warning = "JPEG end-of-image marker not found at the end of the downloaded data (possible trailing padding).";
                }

                return true;
        }
    }
}
