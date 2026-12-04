namespace PentaxK200D.Camera.Simulation;

/// <summary>
/// A small baseline JPEG encoder (4:4:4, no dependencies) so the simulator can produce pictures without WPF/WIC in this project
/// (audit P1-12). Huffman tables are deliberately simple and valid rather than efficient: every DC category gets a 4-bit code and
/// every AC run/size symbol an 8-bit code, so no table has to be remembered or optimised - files are about twice the size of an
/// optimised encoder's, which does not matter for a test tool. Output is checked by decoding it with WIC in the Analysis tests.
/// </summary>
internal static class JpegWriter
{
    private static readonly byte[] Zigzag =
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63
    ];

    private static readonly int[] LumaQuant =
    [
        16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55, 14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92, 49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99
    ];

    private static readonly int[] ChromaQuant =
    [
        17, 18, 24, 47, 99, 99, 99, 99, 18, 21, 26, 66, 99, 99, 99, 99, 24, 26, 56, 99, 99, 99, 99, 99, 47, 66, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99
    ];

    private static readonly float[,] Cos = BuildCosines();

    // AC symbols in table order: the symbol at index i gets the 8-bit code i. 160 (run 0..15 x size 1..10) + EOB + ZRL = 162.
    private static readonly byte[] AcSymbols = BuildAcSymbols();
    private static readonly int[] AcCodeOfSymbol = BuildAcCodes(AcSymbols);

    /// <summary>Encodes interleaved RGB (3 bytes per pixel, row-major). <paramref name="exifApp1"/> is the full APP1 payload (starting "Exif\0\0"), or null.</summary>
    public static byte[] Encode(ReadOnlySpan<byte> rgb, int width, int height, int quality, byte[]? exifApp1)
    {
        if (rgb.Length < width * height * 3)
        {
            throw new ArgumentException("RGB buffer is smaller than width x height x 3.", nameof(rgb));
        }

        var qL = ScaleQuant(LumaQuant, quality);
        var qC = ScaleQuant(ChromaQuant, quality);
        var output = new MemoryStream(width * height / 2);

        output.Write([0xFF, 0xD8]);
        if (exifApp1 is { Length: > 0 and < 65000 })
        {
            WriteSegment(output, 0xE1, exifApp1);
        }

        WriteSegment(output, 0xDB, Concat([0x00], Zig(qL)));
        WriteSegment(output, 0xDB, Concat([0x01], Zig(qC)));
        WriteSegment(output, 0xC0, [8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 3, 1, 0x11, 0, 2, 0x11, 1, 3, 0x11, 1]);

        var dcBits = new byte[16];
        dcBits[3] = 12;                                           // twelve 4-bit codes
        WriteSegment(output, 0xC4, Concat([0x00], dcBits, Enumerable.Range(0, 12).Select(i => (byte)i).ToArray()));
        var acBits = new byte[16];
        acBits[7] = 162;                                          // 162 eight-bit codes
        WriteSegment(output, 0xC4, Concat([0x10], acBits, AcSymbols));
        WriteSegment(output, 0xDA, [3, 1, 0x00, 2, 0x00, 3, 0x00, 0, 63, 0]);

        var bits = new BitWriter(output);
        var prevDc = new int[3];
        var block = new float[3][];
        for (var c = 0; c < 3; c++)
        {
            block[c] = new float[64];
        }

        var coeffs = new int[64];
        for (var by = 0; by < (height + 7) / 8; by++)
        {
            for (var bx = 0; bx < (width + 7) / 8; bx++)
            {
                for (var y = 0; y < 8; y++)
                {
                    var sy = Math.Min(height - 1, (by * 8) + y);
                    for (var x = 0; x < 8; x++)
                    {
                        var sx = Math.Min(width - 1, (bx * 8) + x);
                        var i = ((sy * width) + sx) * 3;
                        float r = rgb[i], g = rgb[i + 1], b = rgb[i + 2];
                        block[0][(y * 8) + x] = (0.299f * r) + (0.587f * g) + (0.114f * b) - 128f;
                        block[1][(y * 8) + x] = (-0.168736f * r) - (0.331264f * g) + (0.5f * b);
                        block[2][(y * 8) + x] = (0.5f * r) - (0.418688f * g) - (0.081312f * b);
                    }
                }

                for (var c = 0; c < 3; c++)
                {
                    Dct(block[c], c == 0 ? qL : qC, coeffs);
                    EncodeBlock(bits, coeffs, ref prevDc[c]);
                }
            }
        }

        bits.Flush();
        output.Write([0xFF, 0xD9]);
        return output.ToArray();
    }

    private static void EncodeBlock(BitWriter bits, int[] zz, ref int prevDc)
    {
        var diff = zz[0] - prevDc;
        prevDc = zz[0];
        var cat = Category(diff);
        bits.Write(cat, 4);                                       // DC code for category c is c itself (codes 0..11, 4 bits)
        if (cat > 0)
        {
            bits.Write(diff < 0 ? diff - 1 : diff, cat);
        }

        var run = 0;
        for (var k = 1; k < 64; k++)
        {
            var v = zz[k];
            if (v == 0)
            {
                run++;
                continue;
            }

            while (run > 15)
            {
                bits.Write(AcCodeOfSymbol[0xF0], 8);
                run -= 16;
            }

            var size = Category(v);
            bits.Write(AcCodeOfSymbol[(run << 4) | size], 8);
            bits.Write(v < 0 ? v - 1 : v, size);
            run = 0;
        }

        if (run > 0)
        {
            bits.Write(AcCodeOfSymbol[0x00], 8);
        }
    }

    private static int Category(int v)
    {
        var a = Math.Abs(v);
        var c = 0;
        while (a > 0)
        {
            c++;
            a >>= 1;
        }

        return c;
    }

    /// <summary>Forward 8x8 DCT of <paramref name="block"/> (level-shifted samples), quantised and written in zigzag order to <paramref name="zigzagOut"/>.</summary>
    private static void Dct(float[] block, int[] quant, int[] zigzagOut)
    {
        Span<float> tmp = stackalloc float[64];
        for (var y = 0; y < 8; y++)
        {
            for (var u = 0; u < 8; u++)
            {
                var s = 0f;
                for (var x = 0; x < 8; x++)
                {
                    s += block[(y * 8) + x] * Cos[u, x];
                }

                tmp[(y * 8) + u] = s;
            }
        }

        Span<float> freq = stackalloc float[64];
        for (var u = 0; u < 8; u++)
        {
            for (var v = 0; v < 8; v++)
            {
                var s = 0f;
                for (var y = 0; y < 8; y++)
                {
                    s += tmp[(y * 8) + u] * Cos[v, y];
                }

                freq[(v * 8) + u] = s;
            }
        }

        for (var k = 0; k < 64; k++)
        {
            var natural = Zigzag[k];
            zigzagOut[k] = (int)MathF.Round(freq[natural] / quant[natural]);
        }
    }

    private static float[,] BuildCosines()
    {
        var m = new float[8, 8];
        for (var u = 0; u < 8; u++)
        {
            var scale = u == 0 ? MathF.Sqrt(1f / 8f) : MathF.Sqrt(2f / 8f);
            for (var x = 0; x < 8; x++)
            {
                m[u, x] = scale * MathF.Cos(((2 * x) + 1) * u * MathF.PI / 16f);
            }
        }

        return m;
    }

    private static byte[] BuildAcSymbols()
    {
        var list = new List<byte> { 0x00, 0xF0 };
        for (var run = 0; run < 16; run++)
        {
            for (var size = 1; size <= 10; size++)
            {
                list.Add((byte)((run << 4) | size));
            }
        }

        return [.. list];
    }

    private static int[] BuildAcCodes(byte[] symbols)
    {
        var codes = new int[256];
        for (var i = 0; i < symbols.Length; i++)
        {
            codes[symbols[i]] = i;
        }

        return codes;
    }

    private static int[] ScaleQuant(int[] table, int quality)
    {
        quality = Math.Clamp(quality, 1, 100);
        var scale = quality < 50 ? 5000 / quality : 200 - (2 * quality);
        return [.. table.Select(q => Math.Clamp(((q * scale) + 50) / 100, 1, 255))];
    }

    /// <summary>A quantisation table in zigzag order, as DQT stores it.</summary>
    private static byte[] Zig(int[] natural) => [.. Zigzag.Select(i => (byte)natural[i])];

    private static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    private static void WriteSegment(Stream s, byte marker, byte[] payload)
    {
        var length = payload.Length + 2;
        s.Write([0xFF, marker, (byte)(length >> 8), (byte)length]);
        s.Write(payload);
    }

    private sealed class BitWriter(Stream output)
    {
        private uint _buffer;
        private int _count;

        public void Write(int value, int length)
        {
            _buffer = (_buffer << length) | ((uint)value & ((1u << length) - 1));
            _count += length;
            while (_count >= 8)
            {
                var b = (byte)(_buffer >> (_count - 8));
                output.WriteByte(b);
                if (b == 0xFF)
                {
                    output.WriteByte(0x00);                      // byte stuffing
                }

                _count -= 8;
            }
        }

        public void Flush()
        {
            if (_count > 0)
            {
                Write((1 << (8 - _count)) - 1, 8 - _count);      // pad with 1 bits
            }
        }
    }
}
