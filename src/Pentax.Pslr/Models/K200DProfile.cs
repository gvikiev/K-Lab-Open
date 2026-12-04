using System.Buffers.Binary;

namespace Pentax.Pslr.Models;

/// <summary>
/// Pentax K200D profile. Byte order, argument chunking, id and status field offsets are a direct port of
/// pkTriggerCord's model table entry and <c>ipslr_status_parse_k200d</c> (pslr_model.c). Status offsets are
/// into the raw 408-byte dump from `[00 08] Get Full Status`.
/// </summary>
public sealed class K200DProfile : ICameraProfile
{
    public uint Id => 0x12cfa;

    public string Name => "K200D";

    public PentaxByteOrder ByteOrder => PentaxByteOrder.BigEndian;

    public ArgumentChunking ArgumentChunking => ArgumentChunking.AllAtOnce;

    public bool OldScsiCommand => false;

    public int StatusBufferSize => 408;

    public bool NeedsExposureModeConversion => true;

    public bool OldBulbMode => true;

    public int IsoMin => 100;

    public int IsoMax => 1600;

    public int FastestShutterSpeedDenominator => 4000;

    public PslrStatus ParseStatus(ReadOnlySpan<byte> statusBuffer)
    {
        if (statusBuffer.Length < StatusBufferSize)
        {
            throw new ArgumentException(
                $"K200D status dump should be {StatusBufferSize} bytes, got {statusBuffer.Length}.",
                nameof(statusBuffer));
        }

        // CurrentAperture/SetAperture (0x34/0x38) and CurrentIso/FixedIso (0x60) deliberately read the same
        // bytes. That is not a porting slip (DeepSeek audit 15 Nov 2026 P0-1, 14 Nov audit P2-2): pkTriggerCord's
        // ipslr_status_parse_k200d does exactly this - current_aperture from buf[0x034]/[0x038] and
        // set_aperture from buf[0x34]/[0x38], current_iso from buf[0x060] and fixed_iso from buf[0x60] - checked
        // against pslr_model.c on master, 16 Nov 2026. No separate "current" offset is known for this body, so
        // the pairs are always equal; don't "fix" one of them without a real-hardware dump that shows a
        // different field. Pinned by K200DProfileTests.
        return new PslrStatus(
            BufferMask: ReadUInt16(statusBuffer, 0x16),
            UserModeFlag: ReadUInt32(statusBuffer, 0x1c),
            SetShutterSpeed: ReadRational(statusBuffer, 0x2c, 0x30),
            CurrentAperture: ReadRational(statusBuffer, 0x034, 0x038),
            SetAperture: ReadRational(statusBuffer, 0x34, 0x38),
            ExposureCompensation: ReadRational(statusBuffer, 0x3c, 0x40),
            CurrentIso: ReadUInt32(statusBuffer, 0x060),
            FixedIso: ReadUInt32(statusBuffer, 0x60),
            AutoIsoMin: ReadUInt32(statusBuffer, 0x64),
            AutoIsoMax: ReadUInt32(statusBuffer, 0x68),
            ImageFormat: ReadUInt32(statusBuffer, 0x78),
            JpegResolution: ReadUInt32(statusBuffer, 0x7c),
            JpegQualityRaw: ReadUInt32(statusBuffer, 0x80),
            RawFormat: ReadUInt32(statusBuffer, 0x84),
            JpegImageTone: ReadUInt32(statusBuffer, 0x88),
            JpegSaturation: ReadUInt32(statusBuffer, 0x8c),
            JpegSharpness: ReadUInt32(statusBuffer, 0x90),
            JpegContrast: ReadUInt32(statusBuffer, 0x94),
            ExposureMode: ReadUInt32(statusBuffer, 0xac),
            AfMode: ReadUInt32(statusBuffer, 0xb8),
            AfPointSelect: ReadUInt32(statusBuffer, 0xbc),
            SelectedAfPoint: ReadUInt32(statusBuffer, 0xc0),
            DriveMode: ReadUInt32(statusBuffer, 0xcc),
            ShakeReduction: ReadUInt32(statusBuffer, 0xda),
            JpegHue: ReadUInt32(statusBuffer, 0xf4),
            CurrentShutterSpeed: ReadRational(statusBuffer, 0x0104, 0x108),
            LightMeterFlags: ReadUInt32(statusBuffer, 0x124),
            LensMinAperture: ReadRational(statusBuffer, 0x13c, 0x140),
            LensMaxAperture: ReadRational(statusBuffer, 0x144, 0x148),
            FocusedAfPoint: ReadUInt32(statusBuffer, 0x150),
            Zoom: ReadRational(statusBuffer, 0x17c, 0x180),
            Focus: ReadInt32(statusBuffer, 0x184));
    }

    private static uint ReadUInt16(ReadOnlySpan<byte> buffer, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(buffer.Slice(offset, 2));

    private static uint ReadUInt32(ReadOnlySpan<byte> buffer, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(buffer.Slice(offset, 4));

    private static int ReadInt32(ReadOnlySpan<byte> buffer, int offset) =>
        BinaryPrimitives.ReadInt32BigEndian(buffer.Slice(offset, 4));

    private static PslrRational ReadRational(ReadOnlySpan<byte> buffer, int nomOffset, int denomOffset) =>
        new((int)ReadUInt32(buffer, nomOffset), (int)ReadUInt32(buffer, denomOffset));
}
