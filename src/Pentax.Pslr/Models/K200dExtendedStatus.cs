using System.Buffers.Binary;

namespace Pentax.Pslr.Models;

/// <summary>
/// Settings the K200D's 408-byte status carries but pkTriggerCord's <c>ipslr_status_parse_k200d</c> does not read - found on a
/// real body (field run 21 Nov 2026, Diagnostics settings sweep: each value written with its own <c>[18 xx]</c> command and the
/// dump read back). <b>Not part of the pkTriggerCord port</b>: <see cref="PslrStatus"/> stays one-to-one with the original
/// parser, and this is this project's own addition. Values are the same numbering the matching setters send
/// (white balance <c>[18 10]</c>, metering <c>[18 03]</c>, flash <c>[18 04]</c> with wireless = 8, colour space <c>[18 23]</c>).
/// <para>Confirmed on a K200D (one body, firmware 1.01.00.05): the first run on Auto Picture (21 Nov 2026), then every white balance preset
/// and both colour spaces written and read back with the dial on M and on P (Diagnostics menu 21, 2 Dec 2026), and the pictures follow the
/// white balance and carry the colour space in their EXIF (menu 22). Still one body and one firmware.</para>
/// </summary>
/// <param name="WhiteBalanceMode">0x06C: 0 Auto ... 9 Manual.</param>
/// <param name="AeMeteringMode">0x0B4: 0 multi-segment, 1 centre-weighted, 2 spot (copies at 0x0C4 and 0x14C).</param>
/// <param name="FlashMode">0x020: the <c>[18 04]</c> numbering, wireless = 8 (copy at 0x0C8, which reads 0 for wireless).</param>
/// <param name="ColorSpace">0x098: 0 sRGB, 1 AdobeRGB.</param>
public sealed record K200dExtendedStatus(uint WhiteBalanceMode, uint AeMeteringMode, uint FlashMode, uint ColorSpace)
{
    public const int WhiteBalanceOffset = 0x06C;
    public const int AeMeteringOffset = 0x0B4;
    public const int FlashModeOffset = 0x020;
    public const int ColorSpaceOffset = 0x098;

    /// <summary>Reads the four fields; null when the dump is shorter than the K200D's 408 bytes.</summary>
    public static K200dExtendedStatus? Parse(ReadOnlySpan<byte> statusBuffer) =>
        statusBuffer.Length < 408
            ? null
            : new K200dExtendedStatus(
                Read(statusBuffer, WhiteBalanceOffset),
                Read(statusBuffer, AeMeteringOffset),
                Read(statusBuffer, FlashModeOffset),
                Read(statusBuffer, ColorSpaceOffset));

    private static uint Read(ReadOnlySpan<byte> buffer, int offset) => BinaryPrimitives.ReadUInt32BigEndian(buffer.Slice(offset, 4));
}
