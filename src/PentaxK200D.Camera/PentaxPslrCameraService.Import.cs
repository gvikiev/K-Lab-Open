using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using Pentax.Pslr.Commands;
using Pentax.Pslr.Diagnostics;
using Pentax.Pslr.Models;
using Pentax.Pslr.Protocol;
using Pentax.Pslr.Transport;
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Configuration;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Services;

/// <summary>ImportPendingFramesAsync: frames left in the camera's buffers (formats, JPEG pair, unused file stems).</summary>
public sealed partial class PentaxPslrCameraService
{
    /// <summary>Frames one import call downloads at most; the rest stay in the camera for the next call (keeps one
    /// session's budget bounded).</summary>
    internal const int MaxFramesPerImport = 4;

    /// <summary>
    /// 18 Nov 2026 UX audit 4.1 / roadmap A4: downloads the frames the buffer mask lists. Per frame, in one session:
    /// download as <see cref="ImportRequest.PreferredFormat"/>, then (only if that fails the signature check) the other
    /// formats; write the file; and only after the file is on disk delete that buffer - the same "never delete unsaved"
    /// rule as <see cref="CaptureAsync"/> (audit P0-3). A protocol or transport error stops the import at once and
    /// leaves the remaining frames in the camera: after an error on a buffer of unknown origin, guessing on is not safe.
    /// ⚠ Hardware-unverified (I-05): that the mask lists exactly the waiting frames, how the body answers a request for a
    /// buffer type the frame was not shot in (an error, or a converted image), and how long a buffered RAW download takes.
    /// </summary>
    public async Task<ImportResult> ImportPendingFramesAsync(ImportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.OutputDirectory))
        {
            return new ImportResult { Success = false, ErrorMessage = "Output directory is required." };
        }

        try
        {
            Directory.CreateDirectory(request.OutputDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new ImportResult { Success = false, ErrorMessage = $"Cannot use output directory '{request.OutputDirectory}': {ex.Message}" };
        }

        var safePrefix = SanitizeFileNamePrefix(request.OutputFilePrefix);
        var formats = ImportFormatOrder(request.PreferredFormat);
        var extraBudget = TimeSpan.FromTicks((RawDownloadAllowance.Ticks * formats.Count + JpegCompanionDownloadAllowance.Ticks) * MaxFramesPerImport);
        var frames = new List<ImportedFrame>();
        var warnings = new List<string>();

        try
        {
            return await WithCameraAsync(async (camera, ct) =>
            {
                // The size the camera is set to decides the pixel size of an imported JPEG, as in a capture (JpegDownloadResolution).
                var importSize = (await TryReadStatusAsync(camera, ct).ConfigureAwait(false))?.JpegResolutionValue;
                var mask = await camera.GetBufferStatusMaskAsync(ct).ConfigureAwait(false);
                var buffers = BuffersInMask(mask);
                string? error = null;
                foreach (var buffer in buffers.Take(MaxFramesPerImport))
                {
                    try
                    {
                        byte[]? bytes = null;
                        CaptureFileFormat? format = null;
                        // Review 21 Nov 2026 (field-test plan): with RAW requested first, the camera may *refuse* a RAW
                        // request for a JPEG-only buffer instead of returning bytes the signature check rejects. A refusal
                        // of one format now moves on to the next; only a buffer every format refuses stops the import,
                        // as before. ⚠ Hardware-unverified: which of the two the K200D does.
                        PentaxProtocolException? lastRefusal = null;
                        var answered = 0;
                        var failedItsCheck = false;   // audit 29 Nov 2026 K3: a format answered with data that failed its signature
                        foreach (var candidate in formats)
                        {
                            byte[] data;
                            try
                            {
                                var candidateType = ToBufferType(candidate);
                                data = await camera.DownloadBufferAsync(
                                    buffer, candidateType, candidateType == PslrBufferType.JpegMax ? JpegDownloadResolution(importSize) : MaxResolution, ct).ConfigureAwait(false);
                                answered++;
                            }
                            catch (PentaxProtocolException refusal) when (refusal.Code is not null)
                            {
                                lastRefusal = refusal;
                                continue;
                            }

                            if (ImageSignature.IsValid(candidate, data, out var warning))
                            {
                                (bytes, format) = (data, candidate);
                                if (warning is not null)
                                {
                                    warnings.Add($"Buffer #{buffer}: {warning}");
                                }

                                break;
                            }

                            failedItsCheck = true;
                        }

                        if ((bytes is null || format is null) && answered == 0 && lastRefusal is not null)
                        {
                            throw lastRefusal; // every format refused: stop the import, as before
                        }

                        if (bytes is null || format is null)
                        {
                            warnings.Add($"Buffer #{buffer}: no download passed a signature check ({string.Join(", ", formats)}) - left in the camera.");
                            continue;
                        }

                        var extension = format switch
                        {
                            CaptureFileFormat.Pef => "pef",
                            CaptureFileFormat.Dng => "dng",
                            _ => "jpg"
                        };
                        string path;
                        try
                        {
                            // One name per buffer, free for all three extensions: a RAW and its JPEG must share it, and
                            // two buffers must not (Review pairs files by name).
                            var stem = UnusedStem(request.OutputDirectory, safePrefix);
                            path = await WriteCapturedFileAsync(request.OutputDirectory, stem, extension, bytes, ct, RefuseLinksInOutputPath).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            error = $"Buffer #{buffer} was downloaded but could not be saved to '{request.OutputDirectory}': {ex.Message}";
                            break;
                        }

                        // Review 20 Nov 2026: the frame is saved - it is reported even if the camera's copy cannot be cleared.
                        frames.Add(new ImportedFrame(buffer, path, format.Value));

                        // Forum-features audit F4 (28 Nov 2026): a RAW+JPEG shot shares one buffer slot, so its JPEG has
                        // to be read before the delete. A failure that keeps the buffer leaves the saved RAW reported.
                        if (format != CaptureFileFormat.Jpeg)
                        {
                            var (companionPath, companionWarning, companionError) = await ImportJpegCompanionAsync(
                                camera, buffer, path, importSize, ct).ConfigureAwait(false);
                            frames[^1] = frames[^1] with { CompanionFilePath = companionPath };
                            if (companionWarning is not null)
                            {
                                warnings.Add(companionWarning);
                            }

                            if (companionError is not null)
                            {
                                error = companionError;
                                break;
                            }
                        }

                        if (failedItsCheck)
                        {
                            // Audit K3: a RAW that came back as garbage must not be lost to the delete that follows a good JPEG.
                            warnings.Add($"Buffer #{buffer}: another format failed its signature check, so only '{Path.GetFileName(path)}' was saved - the frame stays in the camera.");
                            continue;
                        }

                        try
                        {
                            await camera.DeleteBufferAsync(buffer, ct).ConfigureAwait(false);
                        }
                        catch (PentaxProtocolException ex)
                        {
                            error = $"Buffer #{buffer} was saved as '{Path.GetFileName(path)}', but the camera refused to clear it ({ex.Message}); "
                                    + "it may be imported again. The import stopped; the remaining frames are still in the camera.";
                            break;
                        }
                    }
                    catch (Exception ex) when (ex is PentaxProtocolException)
                    {
                        error = $"Buffer #{buffer}: the camera refused the download ({ex.Message}). The import stopped; the remaining frames are still in the camera.";
                        break;
                    }
                }

                var status = await ReadStatusAsync(camera, ct).ConfigureAwait(false);
                var after = await camera.GetBufferStatusMaskAsync(ct).ConfigureAwait(false);
                return new ImportResult
                {
                    Success = error is null,
                    ErrorMessage = error,
                    Frames = frames,
                    Warnings = warnings,
                    LeftInCamera = CountPendingBuffers(after),
                    Status = status
                };
            }, "import buffered frames", cancellationToken, extraBudget: extraBudget).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PentaxTransportException or PentaxProtocolException)
        {
            return new ImportResult { Success = false, Frames = frames, Warnings = warnings, ErrorMessage = ex.Message };
        }
        catch (OperationCanceledException)
        {
            return new ImportResult { Success = false, Frames = frames, Warnings = warnings, ErrorMessage = "Cancelled or timed out." };
        }
    }

    /// <summary>
    /// The camera's JPEG of an imported RAW frame, saved next to it. A refusal of the request (the camera answered with a
    /// status code) means the buffer holds no JPEG. An <c>Error</c> means the buffer must not be deleted.
    /// ⚠ Hardware-unverified (I-05): what the K200D answers to a JPEG request for a RAW-only buffer - it may return the
    /// frame's preview JPEG, which is then saved as the companion (an extra file, never a lost one).
    /// </summary>
    private async Task<(string? Path, string? Warning, string? Error)> ImportJpegCompanionAsync(
        PentaxCamera camera, int buffer, string rawPath, JpegResolution? size, CancellationToken ct)
    {
        byte[] jpeg;
        try
        {
            jpeg = await camera.DownloadBufferAsync(buffer, PslrBufferType.JpegMax, JpegDownloadResolution(size), ct).ConfigureAwait(false);
        }
        catch (PentaxProtocolException ex) when (ex.Code is not null)
        {
            return (null, null, null);
        }
        catch (PentaxProtocolException ex)
        {
            return (null, null, $"Buffer #{buffer}: the RAW was saved as '{Path.GetFileName(rawPath)}', but reading its JPEG failed "
                                + $"({ex.Message}). The frame stays in the camera.");
        }

        if (!ImageSignature.IsValid(CaptureFileFormat.Jpeg, jpeg, out var signatureWarning))
        {
            return (null, $"Buffer #{buffer}: the JPEG companion failed its signature check - not saved.", null);
        }

        try
        {
            var path = await WriteCapturedFileAsync(
                Path.GetDirectoryName(rawPath)!, Path.GetFileNameWithoutExtension(rawPath), "jpg", jpeg, ct, RefuseLinksInOutputPath)
                .ConfigureAwait(false);
            return (path, signatureWarning is null ? null : $"Buffer #{buffer}: {signatureWarning}", null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, null, $"Buffer #{buffer}: the RAW was saved, but its JPEG could not be saved ({ex.Message}). The frame stays in the camera.");
        }
    }

    private static string UnusedStem(string directory, string prefix)
    {
        for (var suffix = 0; suffix < 1000; suffix++)
        {
            var stem = suffix == 0 ? prefix : $"{prefix}_{suffix}";
            if (!new[] { "pef", "dng", "jpg" }.Any(e => File.Exists(Path.Combine(directory, $"{stem}.{e}"))))
            {
                return stem;
            }
        }

        throw new IOException($"Could not find an unused file name for '{prefix}' in '{directory}'.");
    }

    /// <summary>A preferred RAW format first, then the other RAW, JPEG always last (a JPEG request for a RAW frame may
    /// succeed with the camera's preview JPEG and hide the RAW). Review 20 Nov 2026: JPEG used to come first when the session
    /// shoots JPEG - but a stranded frame may be a RAW one (shot before the format was changed, or from the body's own
    /// button), and a JPEG answer would have the RAW deleted from the camera.
    /// ⚠ Hardware-unverified: what the K200D returns for a RAW request on a JPEG-only buffer (the signature check rejects it).</summary>
    internal static IReadOnlyList<CaptureFileFormat> ImportFormatOrder(CaptureFileFormat preferred) =>
        new[] { preferred is CaptureFileFormat.Jpeg ? CaptureFileFormat.Pef : preferred, CaptureFileFormat.Pef, CaptureFileFormat.Dng, CaptureFileFormat.Jpeg }
            .Distinct().ToList();

    /// <summary>Buffer numbers whose bit is set, lowest first (the same bit-to-number rule as the capture's buffer wait).</summary>
    internal static IReadOnlyList<int> BuffersInMask(uint mask)
    {
        var list = new List<int>();
        for (var bit = 0; bit < 32; bit++)
        {
            if ((mask & (1u << bit)) != 0)
            {
                list.Add(bit);
            }
        }

        return list;
    }
}
