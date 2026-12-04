using System.Text;

namespace PentaxK200D.Camera.Simulation;

/// <summary>The EXIF facts of a simulated shot - the values the picture was really "taken" with, so the app's analysis reads settings that match the file.</summary>
internal sealed record ExifInfo(
    int Orientation, double ExposureTime, double FNumber, int Iso, double ExposureBiasEv, double FocalLengthMm,
    bool FlashFired, int MeteringMode, int ExposureProgram, bool ManualWhiteBalance, bool AdobeRgb, DateTime Taken,
    int Width, int Height);

/// <summary>Builds the APP1 (EXIF) payload of a JPEG: a little-endian TIFF with IFD0 and the Exif sub-IFD. Only the tags the app's
/// metadata reader and the analysis use; no MakerNote (the simulator does not fake Pentax-private data).</summary>
internal static class ExifWriter
{
    private const ushort Ascii = 2, Short = 3, Long = 4, Rational = 5, Undefined = 7, SRational = 10;

    private sealed record Entry(ushort Tag, ushort Type, int Count, byte[] Value);

    public static byte[] BuildApp1(ExifInfo e)
    {
        var dateText = e.Taken.ToString("yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

        // IFD0 entries except the Exif pointer (added once its offset is known) - sorted by tag as TIFF requires.
        var ifd0 = new List<Entry>
        {
            Text(271, "PENTAX"),
            Text(272, "PENTAX K200D"),
            ShortEntry(274, e.Orientation),
            Text(305, "K-Lab camera simulator"),
            Text(306, dateText)
        };
        var exif = new List<Entry>
        {
            RationalEntry(33434, e.ExposureTime >= 1 ? ((uint)Math.Round(e.ExposureTime * 10), 10u) : (1u, (uint)Math.Max(1, Math.Round(1 / e.ExposureTime)))),
            RationalEntry(33437, ((uint)Math.Round(e.FNumber * 10), 10u)),
            ShortEntry(34850, e.ExposureProgram),
            ShortEntry(34855, e.Iso),
            new Entry(36864, Undefined, 4, "0230"u8.ToArray()),
            Text(36867, dateText),
            SignedRational(37380, (int)Math.Round(e.ExposureBiasEv * 3), 3),
            ShortEntry(37383, e.MeteringMode),
            ShortEntry(37385, e.FlashFired ? 1 : 0),
            RationalEntry(37386, ((uint)Math.Round(e.FocalLengthMm * 10), 10u)),
            ShortEntry(40961, e.AdobeRgb ? 0xFFFF : 1),
            LongEntry(40962, e.Width),
            LongEntry(40963, e.Height),
            ShortEntry(41987, e.ManualWhiteBalance ? 1 : 0),
            ShortEntry(41989, (int)Math.Round(e.FocalLengthMm * 1.5))
        };

        const int headerSize = 8;
        var ifd0Count = ifd0.Count + 1;                                   // + Exif pointer
        var ifd0Size = 2 + (ifd0Count * 12) + 4;
        var exifOffset = headerSize + ifd0Size;
        var exifSize = 2 + (exif.Count * 12) + 4;
        var dataStart = exifOffset + exifSize;

        ifd0.Add(LongEntry(34665, exifOffset));
        ifd0.Sort((a, b) => a.Tag.CompareTo(b.Tag));
        exif.Sort((a, b) => a.Tag.CompareTo(b.Tag));

        var tiff = new MemoryStream();
        tiff.Write("II"u8);
        WriteU16(tiff, 42);
        WriteU32(tiff, headerSize);

        var data = new MemoryStream();
        WriteIfd(tiff, data, ifd0, dataStart);
        WriteIfd(tiff, data, exif, dataStart);
        tiff.Write(data.ToArray());

        var payload = new MemoryStream();
        payload.Write("Exif\0\0"u8);
        payload.Write(tiff.ToArray());
        return payload.ToArray();
    }

    private static void WriteIfd(Stream ifd, MemoryStream data, List<Entry> entries, int dataStart)
    {
        WriteU16(ifd, entries.Count);
        foreach (var entry in entries)
        {
            WriteU16(ifd, entry.Tag);
            WriteU16(ifd, entry.Type);
            WriteU32(ifd, entry.Count);
            if (entry.Value.Length <= 4)
            {
                ifd.Write(entry.Value);
                ifd.Write(new byte[4 - entry.Value.Length]);
            }
            else
            {
                WriteU32(ifd, dataStart + (int)data.Length);
                data.Write(entry.Value);
                if (data.Length % 2 != 0)
                {
                    data.WriteByte(0);                                    // keep values word-aligned
                }
            }
        }

        WriteU32(ifd, 0);                                                 // no next IFD
    }

    private static Entry Text(ushort tag, string value)
    {
        var bytes = Encoding.ASCII.GetBytes(value + "\0");
        return new Entry(tag, Ascii, bytes.Length, bytes);
    }

    private static Entry ShortEntry(ushort tag, int value) => new(tag, Short, 1, [(byte)value, (byte)(value >> 8)]);

    private static Entry LongEntry(ushort tag, int value) => new(tag, Long, 1, BitConverter.GetBytes(value));

    private static Entry RationalEntry(ushort tag, (uint Numerator, uint Denominator) r) =>
        new(tag, Rational, 1, [.. BitConverter.GetBytes(r.Numerator), .. BitConverter.GetBytes(r.Denominator)]);

    private static Entry SignedRational(ushort tag, int numerator, int denominator) =>
        new(tag, SRational, 1, [.. BitConverter.GetBytes(numerator), .. BitConverter.GetBytes(denominator)]);

    private static void WriteU16(Stream s, int v) => s.Write([(byte)v, (byte)(v >> 8)]);

    private static void WriteU32(Stream s, int v) => s.Write(BitConverter.GetBytes(v));
}
