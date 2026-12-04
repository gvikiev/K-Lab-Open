using System.Collections.Immutable;
using System.Globalization;

namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// 8-bit tonal histogram of the analysed decode (roadmap A2): 256 bins each for luma, red, green and blue.
/// <para>
/// The pixels are the <b>decoded JPEG</b> the other metrics use - the camera's JPEG, the JPEG companion of a
/// RAW+JPEG capture, or the JPEG preview embedded in a RAW container - at the bounded analysis size. It is
/// therefore a histogram of the camera's tone-curved, white-balanced 8-bit output, never of RAW sensor data;
/// <see cref="SourceKind"/> and <see cref="SourceDescription"/> exist so a reader can say so.
/// </para>
/// <para>
/// Luma bins use exactly the luma the clipping counts use (BT.709 weights in sRGB gamma space, rounded to the
/// nearest integer), so for any threshold <c>t</c> the sum of <see cref="Luma"/> bins <c>t..255</c> equals the
/// highlight count <see cref="ClippingMetrics"/> reports at that threshold, and the same holds per channel.
/// </para>
/// </summary>
public sealed record ImageHistogram
{
    /// <summary>Number of bins per channel: one per 8-bit value, 0-255.</summary>
    public const int BinCount = 256;

    /// <summary>Pixel counts per rounded BT.709 luma value, index = value (0-255).</summary>
    public required ImmutableArray<int> Luma { get; init; }

    /// <summary>Pixel counts per red byte value, index = value (0-255).</summary>
    public required ImmutableArray<int> Red { get; init; }

    /// <summary>Pixel counts per green byte value, index = value (0-255).</summary>
    public required ImmutableArray<int> Green { get; init; }

    /// <summary>Pixel counts per blue byte value, index = value (0-255).</summary>
    public required ImmutableArray<int> Blue { get; init; }

    /// <summary>Number of pixels counted; every channel's bins sum to this.</summary>
    public required int TotalPixels { get; init; }

    /// <summary>Which file kind supplied the decoded pixels (plain JPEG, companion JPEG, embedded preview).</summary>
    public required AnalyzedSourceKind SourceKind { get; init; }

    /// <summary>Width of the decode the histogram was counted on, as decoded (before EXIF orientation, which
    /// a histogram does not depend on) - not the file's full resolution.</summary>
    public required int DecodedPixelWidth { get; init; }

    /// <summary>Height of the decode the histogram was counted on, as decoded (before EXIF orientation).</summary>
    public required int DecodedPixelHeight { get; init; }

    /// <summary>Largest single bin across all four channels - a convenience for scaling a plot.</summary>
    public int MaxBinCount
    {
        get
        {
            var max = 0;
            foreach (var channel in new[] { Luma, Red, Green, Blue })
            {
                if (channel.IsDefault)
                {
                    continue;
                }

                foreach (var count in channel)
                {
                    if (count > max)
                    {
                        max = count;
                    }
                }
            }

            return max;
        }
    }

    /// <summary>
    /// One plain sentence naming what was counted, e.g. "Histogram of the decoded JPEG companion (1600x1067),
    /// not of the RAW data." Always states that the source is a decoded 8-bit image.
    /// </summary>
    public string SourceDescription
    {
        get
        {
            var size = string.Create(
                CultureInfo.InvariantCulture, $"{DecodedPixelWidth}x{DecodedPixelHeight}");
            return SourceKind switch
            {
                AnalyzedSourceKind.CompanionJpeg =>
                    $"Histogram of the decoded JPEG companion ({size}), not of the RAW data.",
                AnalyzedSourceKind.EmbeddedJpegPreview =>
                    $"Histogram of the JPEG preview embedded in the RAW file ({size}), not of the RAW data.",
                AnalyzedSourceKind.RawCodecRender =>
                    $"Histogram of the Windows RAW codec's render of the file ({size}), not of the RAW data or the camera JPEG.",
                _ => $"Histogram of the decoded image file ({size}), 8-bit camera output."
            };
        }
    }
}
