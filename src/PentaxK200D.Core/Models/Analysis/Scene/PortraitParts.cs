namespace PentaxK200D.Core.Models.Analysis;

/// <summary>What a cell of <see cref="PortraitParts"/> shows (MediaPipe selfie multiclass order).</summary>
public enum PortraitClass : byte
{
    Background = 0,
    Hair = 1,
    BodySkin = 2,
    FaceSkin = 3,
    Clothes = 4,
    Other = 5,
}

/// <summary>
/// Vision features stage 2: the parts of a person in a square around the main face - a <see cref="Size"/> x <see cref="Size"/> map of
/// <see cref="PortraitClass"/>, run-length encoded as (class, count) pairs in rows from the top of the upright square.
/// <see cref="Origin"/>, <see cref="AlongTop"/> and <see cref="AlongLeft"/> are the square's top-left, top-right and bottom-left
/// corners in native-frame fractions (it may reach outside the frame). Beard counts as face skin and a fur hat may count as hair.
/// An additive field of <see cref="DetectedRegion"/>.
/// </summary>
public sealed record PortraitParts(int Size, int[] Runs, NativePoint Origin, NativePoint AlongTop, NativePoint AlongLeft)
{
    public static PortraitParts Encode(int size, ReadOnlySpan<byte> cells, NativePoint origin, NativePoint alongTop, NativePoint alongLeft)
    {
        if (size <= 0 || cells.Length != size * size)
        {
            throw new ArgumentException("The cells do not fill the square.", nameof(cells));
        }

        var runs = new List<int>();
        var current = cells[0];
        var length = 0;
        foreach (var cell in cells)
        {
            if (cell != current)
            {
                runs.Add(current);
                runs.Add(length);
                current = cell;
                length = 0;
            }

            length++;
        }

        runs.Add(current);
        runs.Add(length);
        return new PortraitParts(size, [.. runs], origin, alongTop, alongLeft);
    }

    /// <summary>The cells back; null when the runs do not fill the square (a damaged stored report).</summary>
    public byte[]? Decode()
    {
        if (Size <= 0 || Size > 1024 || Runs is null || Runs.Length % 2 != 0)
        {
            return null;
        }

        var cells = new byte[Size * Size];
        var at = 0;
        for (var i = 0; i < Runs.Length; i += 2)
        {
            int value = Runs[i], count = Runs[i + 1];
            if (value is < 0 or > 5 || count <= 0 || count > cells.Length - at)
            {
                return null;
            }

            Array.Fill(cells, (byte)value, at, count);
            at += count;
        }

        return at == cells.Length ? cells : null;
    }

    /// <summary>The native point of a position in the square, (0,0) top-left to (1,1) bottom-right.</summary>
    public NativePoint Native(double u, double v) => new(
        Origin.X + ((AlongTop.X - Origin.X) * u) + ((AlongLeft.X - Origin.X) * v),
        Origin.Y + ((AlongTop.Y - Origin.Y) * u) + ((AlongLeft.Y - Origin.Y) * v));

    /// <summary>The position of a native point in the square (0,0 top-left - 1,1 bottom-right); null for a degenerate square.</summary>
    public (double U, double V)? Locate(NativePoint native)
    {
        double ax = AlongTop.X - Origin.X, ay = AlongTop.Y - Origin.Y, bx = AlongLeft.X - Origin.X, by = AlongLeft.Y - Origin.Y;
        var det = (ax * by) - (bx * ay);
        double x = native.X - Origin.X, y = native.Y - Origin.Y;
        return Math.Abs(det) < 1e-12 ? null : (((x * by) - (bx * y)) / det, ((ax * y) - (ay * x)) / det);
    }

    /// <summary>The height (0 top - 1 bottom) of a native point in the square; null for a degenerate square.</summary>
    public double? Down(NativePoint native) => Locate(native)?.V;
}
