using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Simulation;

internal sealed record DustSpot(double X, double Y, double RadiusPx, double Strength);

internal sealed record HotPixel(double X, double Y);

/// <summary>Everything the renderer needs for one shot (built by the simulator from the camera state and the tester's control).</summary>
internal sealed class ShotParameters
{
    public required SimScene Scene { get; init; }

    /// <summary>Sensor size in pixels (the stored frame; a vertically held camera still stores a landscape frame).</summary>
    public required int Width { get; init; }

    public required int Height { get; init; }

    public required double Shutter { get; init; }

    public required double Aperture { get; init; }

    public required int Iso { get; init; }

    /// <summary>Stops by which the subject / background are over-exposed (+) or under-exposed (-); see <see cref="ExposureModel.OverStops"/>.</summary>
    public required double SubjectOverStops { get; init; }

    public required double BackgroundOverStops { get; init; }

    /// <summary>True when autofocus landed on the scene's focus target (see <see cref="SceneSpec.FocusLayerIsSubject"/>); false = a focus miss.</summary>
    public required bool FocusHit { get; init; }

    public double FocalLengthMm { get; init; } = ExposureModel.FocalLengthMm;

    public bool Tripod { get; init; } = true;

    public int Orientation { get; init; } = 1;

    public double RollDegrees { get; init; }

    public double SubjectX { get; init; }

    public double SubjectY { get; init; }

    public int SceneColorTempK { get; init; } = 5500;

    /// <summary>White balance of the camera: null = Auto (it follows the scene's light), otherwise a fixed temperature.</summary>
    public int? CameraColorTempK { get; init; }

    public JpegImageTone Tone { get; init; } = JpegImageTone.Natural;

    public IReadOnlyList<DustSpot> Dust { get; init; } = [];

    public IReadOnlyList<HotPixel> HotPixels { get; init; } = [];

    public int Seed { get; init; } = 1;

    public int Quality { get; init; } = 88;

    public required ExifInfo Exif { get; init; }
}

/// <summary>
/// Renders one simulated photograph: the scene is drawn in two layers (subject, background), each is blurred by its defocus (aperture,
/// focus hit or miss), exposed by its own over/under-exposure and composed in linear light; then camera shake, white balance, tone
/// curve, sensor noise (ISO), dust and hot pixels are applied, and the result is stored as JPEG with matching EXIF. All of it is
/// deterministic for a given <see cref="ShotParameters"/> (the seed drives noise and shake direction).
/// <para>The point is that the camera's settings <i>visibly</i> change the picture the way they would on a body: more EV makes it
/// brighter and clips highlights, a high ISO adds noise, a wide aperture blurs the far layer, a focus miss blurs the subject, a slow
/// handheld shutter smears everything, a wrong white balance tints it. It is not a sensor simulation and makes no claim about the K200D's
/// image quality.</para>
/// </summary>
internal static class FrameRenderer
{
    /// <summary>The finished JPEG: the rendered picture with the EXIF of <see cref="ShotParameters.Exif"/>.</summary>
    public static byte[] Render(ShotParameters p) =>
        JpegWriter.Encode(RenderRgb(p), p.Width, p.Height, p.Quality, ExifWriter.BuildApp1(p.Exif));

    /// <summary>The picture as interleaved 8-bit RGB (width x height x 3), before JPEG encoding - what the tests measure.</summary>
    public static byte[] RenderRgb(ShotParameters p)
    {
        var w = p.Width;
        var h = p.Height;
        var n = w * h;
        var spec = SceneLibrary.Spec(p.Scene);

        var sub = new float[4][];            // premultiplied subject r,g,b and its coverage
        var bgd = new float[3][];
        for (var i = 0; i < 4; i++) { sub[i] = new float[n]; }
        for (var i = 0; i < 3; i++) { bgd[i] = new float[n]; }

        var aspect = OrientationMap.IsPortrait(p.Orientation) ? (double)h / w : (double)w / h;
        var cos = Math.Cos(p.RollDegrees * Math.PI / 180);
        var sin = Math.Sin(p.RollDegrees * Math.PI / 180);

        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                var (ud, vd) = OrientationMap.SensorToDisplay((x + 0.5) / w, (y + 0.5) / h, p.Orientation);
                var sx = (ud - 0.5) * aspect;
                var sy = vd - 0.5;
                var rx = (sx * cos) - (sy * sin);
                var ry = (sx * sin) + (sy * cos) + 0.5;      // roll about the frame centre
                var px = SceneLibrary.Shade(p.Scene, rx, ry, p.SubjectX, p.SubjectY);
                var i = (y * w) + x;
                sub[0][i] = px.Sr * px.Alpha; sub[1][i] = px.Sg * px.Alpha; sub[2][i] = px.Sb * px.Alpha; sub[3][i] = px.Alpha;
                bgd[0][i] = px.Br; bgd[1][i] = px.Bg; bgd[2][i] = px.Bb;
            }
        });

        // Defocus: the layer that is in focus stays sharp, the other blurs in proportion to 1/N (a wide aperture blurs more).
        var scale = w / 1536.0;
        var dof = 22 * scale / p.Aperture * spec.DepthFactor;
        var subjectInFocus = p.FocusHit == spec.FocusLayerIsSubject;
        var subjectRadius = subjectInFocus ? 0 : (int)Math.Round(dof * 1.1);
        var backgroundRadius = subjectInFocus ? (int)Math.Round(dof) : 0;
        if (p.Aperture >= 20)
        {
            // Diffraction at the smallest stops softens both layers a little.
            subjectRadius = Math.Max(subjectRadius, 1);
            backgroundRadius = Math.Max(backgroundRadius, 1);
        }

        Parallel.Invoke(
            () => BlurPlanes(sub, w, h, subjectRadius),
            () => BlurPlanes(bgd, w, h, backgroundRadius));

        // Exposure per layer (18 % grey = 1), composed in linear light.
        var gs = (float)(0.18 * Math.Pow(2, p.SubjectOverStops));
        var gb = (float)(0.18 * Math.Pow(2, p.BackgroundOverStops));
        var color = new float[3][];
        for (var c = 0; c < 3; c++)
        {
            color[c] = new float[n];
            var s = sub[c];
            var b = bgd[c];
            var a = sub[3];
            var o = color[c];
            Parallel.For(0, h, y =>
            {
                for (var i = y * w; i < (y + 1) * w; i++)
                {
                    o[i] = (s[i] * gs) + ((1 - a[i]) * b[i] * gb);
                }
            });
        }

        // Camera shake: a slow shutter without a tripod smears the whole frame along one axis.
        var shakeLimit = 1.0 / (1.5 * p.FocalLengthMm);
        if (!p.Tripod && p.Shutter > shakeLimit * 1.1)
        {
            var length = (int)Math.Min(40 * scale, ((p.Shutter / shakeLimit) - 1) * 10 * scale);
            if (length >= 2)
            {
                var vertical = (p.Seed & 1) == 1;
                foreach (var plane in color)
                {
                    BoxBlurAxis(plane, w, h, length / 2, vertical);
                }
            }
        }

        // White balance: the camera divides by the light it assumes; the picture keeps the scene's light divided by that.
        var sceneLight = TempToRgb(p.SceneColorTempK);
        var assumed = TempToRgb(p.CameraColorTempK ?? p.SceneColorTempK);
        var gainR = (float)((sceneLight.R / assumed.R) / (sceneLight.G / assumed.G));
        var gainB = (float)((sceneLight.B / assumed.B) / (sceneLight.G / assumed.G));

        var (contrast, saturation, lift) = p.Tone switch
        {
            JpegImageTone.Bright => (1.10f, 1.10f, 0.03f),
            JpegImageTone.Portrait => (0.92f, 0.95f, 0.0f),
            JpegImageTone.Landscape => (1.10f, 1.25f, 0.0f),
            JpegImageTone.Vibrant => (1.15f, 1.45f, 0.0f),
            JpegImageTone.Monochrome => (1.05f, 0.0f, 0.0f),
            _ => (1.0f, 1.0f, 0.0f)
        };

        // ISO noise: grows with the gain, stronger in the shadows, partly shared between channels (luminance noise) and partly not (colour noise).
        var sigma = (float)(0.0025 + (0.005 * Math.Log2(p.Iso / 100.0)));

        var rgb = new byte[n * 3];
        Parallel.For(0, h, y =>
        {
            var rng = new XorShift((uint)(p.Seed * 7919) + ((uint)y * 2654435761u) + 1);
            for (var x = 0; x < w; x++)
            {
                var i = (y * w) + x;
                var r = color[0][i] * gainR;
                var g = color[1][i];
                var b = color[2][i] * gainB;

                var v0 = Encode(r);
                var v1 = Encode(g);
                var v2 = Encode(b);

                var luma = (0.299f * v0) + (0.587f * v1) + (0.114f * v2);
                v0 = luma + ((v0 - luma) * saturation);
                v1 = luma + ((v1 - luma) * saturation);
                v2 = luma + ((v2 - luma) * saturation);
                v0 = ((v0 - 0.5f) * contrast) + 0.5f + lift;
                v1 = ((v1 - 0.5f) * contrast) + 0.5f + lift;
                v2 = ((v2 - 0.5f) * contrast) + 0.5f + lift;

                var shadow = 1f + (1.2f * (1f - Math.Clamp(luma, 0f, 1f)));
                var common = rng.NextGaussian();
                v0 += sigma * shadow * ((0.6f * common) + (0.8f * rng.NextGaussian()));
                v1 += sigma * shadow * ((0.6f * common) + (0.8f * rng.NextGaussian()));
                v2 += sigma * shadow * ((0.6f * common) + (0.8f * rng.NextGaussian()));

                var o = i * 3;
                rgb[o] = ToByte(v0); rgb[o + 1] = ToByte(v1); rgb[o + 2] = ToByte(v2);
            }
        });

        ApplyDust(rgb, w, h, p);
        ApplyHotPixels(rgb, w, p);

        return rgb;
    }

    /// <summary>Dust specks sit on the sensor, so they are at the same place in every frame; they only show when the aperture is small
    /// (f/8 and above) and darken what is behind them.</summary>
    private static void ApplyDust(byte[] rgb, int w, int h, ShotParameters p)
    {
        var visibility = Math.Clamp((p.Aperture - 4) / 14.0, 0, 1);
        if (visibility <= 0.02)
        {
            return;
        }

        var scale = w / 1536.0;
        foreach (var d in p.Dust)
        {
            var cx = d.X * w;
            var cy = d.Y * h;
            var sigma = Math.Max(1.0, d.RadiusPx * scale * 0.6);
            var depth = d.Strength * visibility * 0.55;
            var reach = (int)Math.Ceiling(sigma * 3);
            for (var y = Math.Max(0, (int)cy - reach); y <= Math.Min(h - 1, (int)cy + reach); y++)
            {
                for (var x = Math.Max(0, (int)cx - reach); x <= Math.Min(w - 1, (int)cx + reach); x++)
                {
                    var dd = ((x - cx) * (x - cx)) + ((y - cy) * (y - cy));
                    var factor = 1 - (depth * Math.Exp(-dd / (2 * sigma * sigma)));
                    var o = ((y * w) + x) * 3;
                    rgb[o] = (byte)(rgb[o] * factor); rgb[o + 1] = (byte)(rgb[o + 1] * factor); rgb[o + 2] = (byte)(rgb[o + 2] * factor);
                }
            }
        }
    }

    /// <summary>Hot pixels show in long exposures and at high ISO, always at the same sensor positions.</summary>
    private static void ApplyHotPixels(byte[] rgb, int w, ShotParameters p)
    {
        if (p.Shutter < 0.5 && p.Iso < 800)
        {
            return;
        }

        var strength = Math.Clamp(0.3 + (0.12 * Math.Log2((Math.Max(p.Shutter, 0.001) / 0.5) + 1)) + (p.Iso >= 800 ? 0.15 : 0), 0, 1);
        var h = rgb.Length / 3 / w;
        foreach (var hot in p.HotPixels)
        {
            var x = (int)(hot.X * w);
            var y = (int)(hot.Y * h);
            if (x < 0 || y < 0 || x >= w || y >= h)
            {
                continue;
            }

            var o = ((y * w) + x) * 3;
            var v = (byte)(255 * strength);
            rgb[o] = Math.Max(rgb[o], v); rgb[o + 1] = Math.Max(rgb[o + 1], v); rgb[o + 2] = Math.Max(rgb[o + 2], v);
        }
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------

    /// <summary>Scene-referred linear value to display value: a soft shoulder (no hard cut until well over exposed), then the sRGB curve.</summary>
    internal static float Encode(float linear)
    {
        var x = linear < 0.8f ? Math.Max(linear, 0f) : 0.8f + (0.2f * (1f - MathF.Exp(-(linear - 0.8f) / 0.2f)));
        return x <= 0.0031308f ? 12.92f * x : (1.055f * MathF.Pow(x, 1f / 2.4f)) - 0.055f;
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)(v * 255f + 0.5f), 0, 255);

    /// <summary>Approximate colour of a light of the given temperature (Tanner Helland's blackbody fit), 0..1 per channel.</summary>
    internal static (double R, double G, double B) TempToRgb(int kelvin)
    {
        var t = Math.Clamp(kelvin, 1000, 15000) / 100.0;
        var r = t <= 66 ? 255 : 329.698727446 * Math.Pow(t - 60, -0.1332047592);
        var g = t <= 66 ? (99.4708025861 * Math.Log(t)) - 161.1195681661 : 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
        var b = t >= 66 ? 255 : t <= 19 ? 0 : (138.5177312231 * Math.Log(t - 10)) - 305.0447927307;
        return (Math.Clamp(r, 1, 255) / 255, Math.Clamp(g, 1, 255) / 255, Math.Clamp(b, 1, 255) / 255);
    }

    private static void BlurPlanes(float[][] planes, int w, int h, int radius)
    {
        if (radius < 1)
        {
            return;
        }

        var r = Math.Max(1, (radius + 1) / 2);
        Parallel.ForEach(planes, plane =>
        {
            for (var pass = 0; pass < 3; pass++)
            {
                BoxBlurAxis(plane, w, h, r, vertical: false);
                BoxBlurAxis(plane, w, h, r, vertical: true);
            }
        });
    }

    /// <summary>One running-sum box blur of half-width <paramref name="r"/> along rows or columns, with edge clamping.</summary>
    private static void BoxBlurAxis(float[] plane, int w, int h, int r, bool vertical)
    {
        var lines = vertical ? w : h;
        var length = vertical ? h : w;
        var step = vertical ? w : 1;
        var window = (2 * r) + 1f;
        Parallel.For(0, lines, line =>
        {
            var start = vertical ? line : line * w;
            var copy = new float[length];
            for (var i = 0; i < length; i++)
            {
                copy[i] = plane[start + (i * step)];
            }

            var sum = 0f;
            for (var k = -r; k <= r; k++)
            {
                sum += copy[Math.Clamp(k, 0, length - 1)];
            }

            for (var i = 0; i < length; i++)
            {
                plane[start + (i * step)] = sum / window;
                sum += copy[Math.Min(length - 1, i + r + 1)] - copy[Math.Max(0, i - r)];
            }
        });
    }

    /// <summary>A small deterministic generator (xorshift32) with a Gaussian draw, so noise is repeatable per row regardless of threading.</summary>
    private struct XorShift(uint seed)
    {
        private uint _s = seed == 0 ? 0x9E3779B9 : seed;

        public float NextFloat()
        {
            _s ^= _s << 13;
            _s ^= _s >> 17;
            _s ^= _s << 5;
            return (_s & 0xFFFFFF) / (float)0x1000000;
        }

        public float NextGaussian()
        {
            // Sum of four uniforms, rescaled to unit variance: cheap and close enough to Gaussian for sensor-like noise.
            var s = NextFloat() + NextFloat() + NextFloat() + NextFloat();
            return (s - 2f) * 1.7320508f;
        }
    }
}

/// <summary>The "sensor" defects: dust specks and hot pixels at fixed positions that depend only on the seed, so they repeat from shot to shot.</summary>
internal static class SensorDefects
{
    public static IReadOnlyList<DustSpot> Dust(int seed, int count)
    {
        var rng = new Random(seed ^ 0x5EED);
        return [.. Enumerable.Range(0, count).Select(_ => new DustSpot(0.05 + (0.9 * rng.NextDouble()), 0.05 + (0.9 * rng.NextDouble()), 3 + (5 * rng.NextDouble()), 0.4 + (0.5 * rng.NextDouble())))];
    }

    public static IReadOnlyList<HotPixel> Hot(int seed, int count = 5)
    {
        var rng = new Random(seed ^ 0x0407);
        return [.. Enumerable.Range(0, count).Select(_ => new HotPixel(0.03 + (0.94 * rng.NextDouble()), 0.03 + (0.94 * rng.NextDouble())))];
    }
}
