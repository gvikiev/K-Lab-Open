using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Simulation;

/// <summary>The built-in procedural scenes of the camera simulator.</summary>
public enum SimScene
{
    /// <summary>A studio portrait: soft wall, face and shoulders.</summary>
    Portrait,

    /// <summary>The same portrait against a bright window: the multi-segment meter exposes for the window and the face comes out dark.</summary>
    BacklitPortrait,

    /// <summary>A glass bottle with a label on a white seamless background, lit unevenly from the left, with a specular strip.</summary>
    Product,

    /// <summary>A coastline at sunrise: sky and sun, mountains, a slightly tilted horizon (camera roll) and dark foreground rocks.</summary>
    Landscape,

    /// <summary>The portrait lit by a single tungsten lamp: slow shutter, high ISO, warm cast, hard to focus.</summary>
    LowLight
}

/// <summary>What the meter, the autofocus and the renderer need to know about a scene.</summary>
/// <param name="SubjectEv100">EV100 at which the subject renders as mid-grey (a brighter scene needs a higher EV).</param>
/// <param name="BackgroundEv100">The same for the background.</param>
/// <param name="ColorTempK">Colour temperature of the light, against which the camera's white balance is judged.</param>
/// <param name="FocusX">Where autofocus must land, in scene units (x centred, y 0 = top .. 1 = bottom).</param>
/// <param name="FocusLayerIsSubject">True when the focus target belongs to the subject layer (a face, a label); false when it is the far
/// layer (a landscape's horizon) - the other layer is then the defocused one.</param>
/// <param name="DepthFactor">How far apart the two layers are in depth (scales the defocus blur).</param>
internal sealed record SceneSpec(
    SimScene Id, string Name, double SubjectEv100, double BackgroundEv100, int ColorTempK,
    double FocusX, double FocusY, bool FocusLayerIsSubject, double DepthFactor);

internal struct ScenePixel
{
    public float Br, Bg, Bb;     // background colour, linear, relative to 18 % grey = 1
    public float Sr, Sg, Sb;     // subject colour (not premultiplied)
    public float Alpha;          // subject coverage 0..1
}

/// <summary>
/// The scenes themselves: pure per-pixel functions in "scene units" (x centred on the frame, y from 0 at the top to 1 at the bottom),
/// painted from signed-distance shapes with plain colours and a little deliberate texture (skin pores, label lines, rock grain) so that
/// sharpness, noise and blur are measurable by the app's analysis. Drawings, not photographs: no copyright, no model release.
/// </summary>
internal static class SceneLibrary
{
    private const double Aa = 0.0016;   // anti-aliasing width, scene units (about 1.6 px at 1024 px frame height)

    public static SceneSpec Spec(SimScene scene) => scene switch
    {
        SimScene.BacklitPortrait => new(scene, "Portrait against a bright window", 9.5, 13.0, 5200, 0.0, 0.34, true, 1.0),
        SimScene.Product => new(scene, "Product (glass bottle)", 10.0, 11.3, 5500, 0.0, 0.70, true, 0.8),
        SimScene.Landscape => new(scene, "Coast at sunrise", 12.0, 13.5, 5200, 0.0, 0.52, false, 0.7),
        SimScene.LowLight => new(scene, "Portrait by a tungsten lamp", 5.5, 3.5, 2900, 0.0, 0.34, true, 1.0),
        _ => new(SimScene.Portrait, "Portrait (studio)", 11.0, 11.3, 5200, 0.0, 0.34, true, 1.0)
    };

    public static ScenePixel Shade(SimScene scene, double x, double y, double subjectDx, double subjectDy)
    {
        var p = new ScenePixel();
        switch (scene)
        {
            case SimScene.Product: ShadeProduct(ref p, x, y, subjectDx, subjectDy); break;
            case SimScene.Landscape: ShadeLandscape(ref p, x, y, subjectDx, subjectDy); break;
            default: ShadePortrait(ref p, scene, x, y, subjectDx, subjectDy); break;
        }

        return p;
    }

    // ---- portrait --------------------------------------------------------------------------------------------------

    private static void ShadePortrait(ref ScenePixel p, SimScene scene, double x, double y, double dx, double dy)
    {
        // Background wall.
        var r2 = ((x * x) + ((y - 0.45) * (y - 0.45))) / 0.9;
        var wall = 1.5 * (1 - (0.55 * Math.Min(1, r2)));
        var tex = 1 + (0.03 * Math.Sin(x * 90) * Math.Sin(y * 70));
        double br = wall * 1.0 * tex, bg = wall * 0.97 * tex, bb = wall * 0.92 * tex;
        if (scene == SimScene.BacklitPortrait)
        {
            var window = Edge(RoundRect(x - 0.46, y - 0.30, 0.20, 0.30, 0.02), 0.012);
            br = Mix(br, 6.0, window); bg = Mix(bg, 6.1, window); bb = Mix(bb, 6.2, window);
        }
        else if (scene == SimScene.LowLight)
        {
            var lamp = 3.0 * Math.Exp(-(((x - 0.5) * (x - 0.5)) + ((y - 0.25) * (y - 0.25))) / 0.02);
            br = (0.5 * wall) + lamp; bg = (0.42 * wall) + (0.8 * lamp); bb = (0.3 * wall) + (0.5 * lamp);
        }

        p.Br = (float)br; p.Bg = (float)bg; p.Bb = (float)bb;

        // Subject: painter's algorithm into a premultiplied accumulator.
        var sx = x - dx;
        var sy = y - dy;
        double pr = 0, pg = 0, pb = 0, a = 0;

        void Paint(double cov, double cr, double cg, double cb)
        {
            if (cov <= 0)
            {
                return;
            }

            pr = (pr * (1 - cov)) + (cr * cov);
            pg = (pg * (1 - cov)) + (cg * cov);
            pb = (pb * (1 - cov)) + (cb * cov);
            a = (a * (1 - cov)) + cov;
        }

        // Shoulders (dark navy clothes, light from the left) and neck.
        var light = 1.1 - (0.35 * (sx + 0.6) / 1.2);
        var weave = 1 + (0.06 * Math.Sin(sx * 520) * Math.Sin(sy * 480));
        Paint(Edge(Ellipse(sx, sy - 1.18, 0.62, 0.62), Aa), 0.10 * light * weave, 0.13 * light * weave, 0.20 * light * weave);
        Paint(Edge(RoundRect(sx, sy - 0.62, 0.07, 0.10, 0.02), Aa), 0.80, 0.58, 0.48);

        // Hair, then the face over it.
        var strands = 1 + (0.25 * Math.Sin((sx * 500) + (sy * 40)));
        Paint(Edge(Ellipse(sx, sy - 0.27, 0.205, 0.235), Aa), 0.13 * strands, 0.085 * strands, 0.06 * strands);
        var fx = sx / 0.19;
        var fy = (sy - 0.37) / 0.25;
        var shade = 0.72 + (0.28 * (1 - Math.Min(1, (fx * fx) + (fy * fy))));
        var lr = 1 - (0.20 * sx / 0.19);
        var pores = 1 + (0.05 * Math.Sin((sx * 420) + (sy * 300)) * Math.Sin((sy * 360) - (sx * 210)));
        var skin = shade * lr * pores;
        Paint(Edge(Ellipse(sx, sy - 0.37, 0.19, 0.25), Aa), 1.35 * skin, 0.98 * skin, 0.82 * skin);

        // Eyes, brows, nose shadow, mouth.
        foreach (var sign in new[] { -1.0, 1.0 })
        {
            var ex = sign * 0.075;
            Paint(Edge(RoundRect(sx - ex, sy - 0.30, 0.035, 0.004, 0.003), Aa), 0.12, 0.08, 0.06);
            Paint(Edge(Ellipse(sx - ex, sy - 0.34, 0.030, 0.0125), Aa), 1.7, 1.7, 1.7);
            Paint(Edge(Ellipse(sx - ex, sy - 0.34, 0.0115, 0.0115), Aa), 0.07, 0.05, 0.04);
            Paint(Edge(Ellipse(sx - ex + 0.004, sy - 0.344, 0.0025, 0.0025), Aa), 8, 8, 8);
        }

        Paint(0.45 * Edge(Ellipse(sx, sy - 0.41, 0.012, 0.02), Aa * 4), 0.55, 0.38, 0.30);
        Paint(Edge(Ellipse(sx, sy - 0.47, 0.048, 0.007), Aa), 0.55, 0.22, 0.20);

        if (a > 0)
        {
            p.Sr = (float)(pr / a); p.Sg = (float)(pg / a); p.Sb = (float)(pb / a);
        }

        p.Alpha = (float)a;
    }

    // ---- product ---------------------------------------------------------------------------------------------------

    private static void ShadeProduct(ref ScenePixel p, double x, double y, double dx, double dy)
    {
        // White seamless paper, darker floor, a soft shadow under the bottle.
        var floor = y > 0.88 ? 0.78 + (0.22 * Math.Clamp((0.94 - y) / 0.06, 0, 1)) : 1.0;
        var paper = 5.0 * (1 - (0.10 * x * x)) * floor;
        var shadow = 0.5 * Edge(Ellipse(x - dx, y - 0.915 - dy, 0.20, 0.028), 0.02);
        paper *= 1 - shadow;
        p.Br = (float)paper; p.Bg = (float)paper; p.Bb = (float)(paper * 0.97);

        var sx = x - dx;
        var sy = y - dy;
        double pr = 0, pg = 0, pb = 0, a = 0;

        void Paint(double cov, double cr, double cg, double cb)
        {
            if (cov <= 0)
            {
                return;
            }

            pr = (pr * (1 - cov)) + (cr * cov);
            pg = (pg * (1 - cov)) + (cg * cov);
            pb = (pb * (1 - cov)) + (cb * cov);
            a = (a * (1 - cov)) + cov;
        }

        // Glass is lit from the left: about 1.3 EV between the left and the right edge of the body (uneven light on purpose).
        var side = Math.Pow(2, 0.65 * Math.Clamp(-sx / 0.135, -1, 1));
        var glass = side * (1 + (0.04 * Math.Sin(sy * 260)));
        Paint(Edge(RoundRect(sx, sy - 0.66, 0.135, 0.25, 0.06), Aa), 0.22 * glass, 0.50 * glass, 0.28 * glass);
        Paint(Edge(Ellipse(sx, sy - 0.43, 0.135, 0.085), Aa), 0.22 * glass, 0.50 * glass, 0.28 * glass);
        Paint(Edge(RoundRect(sx, sy - 0.28, 0.045, 0.14, 0.01), Aa), 0.22 * glass, 0.50 * glass, 0.28 * glass);
        Paint(Edge(RoundRect(sx, sy - 0.135, 0.05, 0.03, 0.01), Aa), 0.10, 0.10, 0.10);

        // Cream label with rows of "printed text" (fine detail for sharpness and text checks).
        var label = Edge(RoundRect(sx, sy - 0.70, 0.12, 0.10, 0.004), Aa);
        Paint(label, 1.5, 1.4, 1.2);
        if (label > 0 && sy > 0.62 && sy < 0.78)
        {
            var row = (int)Math.Floor((sy - 0.62) / 0.016);
            var len = 0.04 + (0.16 * Hash(row * 7 + 3));
            var bar = row % 2 == 0 && Math.Abs(sx) < len && ((int)Math.Floor((sx + 0.12) / 0.006) % 3 != 0) ? 1.0 : 0.0;
            Paint(label * bar, 0.15, 0.13, 0.11);
        }

        // Specular strip and a hard glare spot on the glass.
        Paint(0.8 * Edge(RoundRect(sx + 0.095, sy - 0.62, 0.007, 0.17, 0.003), Aa), 7, 7, 7);
        Paint(Edge(Ellipse(sx + 0.07, sy - 0.50, 0.015, 0.015), Aa), 20, 20, 20);

        if (a > 0)
        {
            p.Sr = (float)(pr / a); p.Sg = (float)(pg / a); p.Sb = (float)(pb / a);
        }

        p.Alpha = (float)a;
    }

    // ---- landscape -------------------------------------------------------------------------------------------------

    private static void ShadeLandscape(ref ScenePixel p, double x, double y, double dx, double dy)
    {
        const double horizon = 0.52;
        double r, g, b;
        if (y < horizon)
        {
            var t = Math.Clamp(y / horizon, 0, 1);
            r = Mix(1.2, 2.3, t); g = Mix(1.7, 2.0, t); b = Mix(2.6, 1.5, t);
            var sun = Math.Exp(-(((x - 0.38) * (x - 0.38)) + ((y - 0.22) * (y - 0.22))) / 0.012);
            r += 9 * sun; g += 8 * sun; b += 5.5 * sun;
            if (((x - 0.38) * (x - 0.38)) + ((y - 0.22) * (y - 0.22)) < 0.0009)
            {
                r = g = b = 60;
            }

            var cloud = Math.Max(0, Math.Sin((x * 7) + (y * 3)) * Math.Sin((x * 3.1) - (y * 9))) * 0.5 * (1 - t);
            r += cloud; g += cloud; b += cloud;

            // Distant mountains.
            var ridge = horizon - (0.10 * Math.Max(0, Math.Sin((x * 5) + 1) + 0.5 * Math.Sin((x * 11) + 2) + 0.3 * Math.Sin(x * 23)) * 0.6);
            if (y > ridge)
            {
                var m = 0.22 + (0.25 * (y - ridge) / 0.1);
                r = 0.18 * m * 3; g = 0.22 * m * 3; b = 0.26 * m * 3;
            }
        }
        else
        {
            var t = (y - horizon) / (1 - horizon);
            var glitter = Math.Pow(Math.Max(0, Math.Sin((x * 160) + (y * 40)) * Math.Sin(y * 220)), 6) * 2.5 * Math.Exp(-(x - 0.38) * (x - 0.38) / 0.05);
            r = (0.55 * (1 - (0.6 * t))) + glitter; g = (0.62 * (1 - (0.6 * t))) + glitter; b = (0.75 * (1 - (0.6 * t))) + glitter;
        }

        p.Br = (float)r; p.Bg = (float)g; p.Bb = (float)b;

        // Foreground rocks: the "subject" layer (near), dark with grain.
        var sx = x - dx;
        var sy = y - dy;
        var rock = 0.80 + (0.07 * Math.Sin(sx * 6)) + (0.04 * Math.Sin((sx * 17) + 1)) + (0.02 * Math.Sin((sx * 41) + 2));
        var cov = Edge(rock - sy, Aa * 2);
        if (cov > 0)
        {
            var grain = 1 + (0.35 * Math.Sin(sx * 300) * Math.Sin(sy * 260)) + (0.2 * Hash((int)Math.Floor(sx * 180) + (31 * (int)Math.Floor(sy * 180))));
            var tone = 0.10 * grain;
            p.Sr = (float)tone; p.Sg = (float)(tone * 0.95); p.Sb = (float)(tone * 0.88);
        }

        p.Alpha = (float)cov;
    }

    // ---- shape helpers ---------------------------------------------------------------------------------------------

    /// <summary>Coverage of a shape whose signed distance is <paramref name="distance"/> (negative inside), anti-aliased over <paramref name="width"/>.</summary>
    private static double Edge(double distance, double width = Aa) => Math.Clamp(0.5 - (distance / width), 0, 1);

    private static double Ellipse(double px, double py, double rx, double ry)
    {
        var k = Math.Sqrt(((px / rx) * (px / rx)) + ((py / ry) * (py / ry)));
        return (k - 1) * Math.Min(rx, ry);
    }

    private static double RoundRect(double px, double py, double hx, double hy, double radius)
    {
        var qx = Math.Abs(px) - hx + radius;
        var qy = Math.Abs(py) - hy + radius;
        return Math.Sqrt((Math.Max(qx, 0) * Math.Max(qx, 0)) + (Math.Max(qy, 0) * Math.Max(qy, 0))) + Math.Min(Math.Max(qx, qy), 0) - radius;
    }

    private static double Mix(double a, double b, double t) => a + ((b - a) * t);

    /// <summary>Deterministic pseudo-random 0..1 from an integer.</summary>
    private static double Hash(int i)
    {
        unchecked
        {
            var h = (uint)i * 2654435761u;
            h ^= h >> 15;
            h *= 2246822519u;
            h ^= h >> 13;
            return (h & 0xFFFFFF) / (double)0x1000000;
        }
    }
}

/// <summary>Where things are on the sensor: the camera's orientation (EXIF 1, 6 or 8) maps between the stored frame and the upright scene.</summary>
internal static class OrientationMap
{
    public static bool IsPortrait(int exifOrientation) => exifOrientation is 6 or 8;

    /// <summary>Upright-display normalised position of the sensor position (<paramref name="us"/>, <paramref name="vs"/>).</summary>
    public static (double U, double V) SensorToDisplay(double us, double vs, int exifOrientation) => exifOrientation switch
    {
        6 => (1 - vs, us),
        8 => (vs, 1 - us),
        _ => (us, vs)
    };

    /// <summary>Sensor position of a scene point (<paramref name="x"/> in scene units, <paramref name="y"/> 0..1).</summary>
    public static (double U, double V) SceneToSensor(double x, double y, int exifOrientation)
    {
        var aspect = IsPortrait(exifOrientation) ? 1.0 / 1.5 : 1.5;
        var ud = (x / aspect) + 0.5;
        return exifOrientation switch
        {
            6 => (y, 1 - ud),
            8 => (1 - y, ud),
            _ => (ud, y)
        };
    }
}

/// <summary>The body's 11-point autofocus and what it does with a subject: picks (or is told) a point and either lands on the subject or misses.</summary>
internal static class FocusModel
{
    private const double HitRadius = 0.10;     // in image heights
    private const double AutoReach = 0.22;

    public readonly record struct Outcome(AfPoint Point, bool Hit);

    /// <summary>Approximate position of each point in the finder, in sensor-normalised coordinates (a 3-5-3 layout; not measured on a real body).</summary>
    public static (double U, double V) Position(AfPoint point) => point switch
    {
        AfPoint.TopLeft => (0.40, 0.38),
        AfPoint.TopMid => (0.50, 0.38),
        AfPoint.TopRight => (0.60, 0.38),
        AfPoint.FarLeft => (0.25, 0.50),
        AfPoint.MidLeft => (0.40, 0.50),
        AfPoint.MidRight => (0.60, 0.50),
        AfPoint.FarRight => (0.75, 0.50),
        AfPoint.BottomLeft => (0.40, 0.62),
        AfPoint.BottomMid => (0.50, 0.62),
        AfPoint.BottomRight => (0.60, 0.62),
        _ => (0.50, 0.50)
    };

    private static readonly AfPoint[] All =
    [
        AfPoint.TopLeft, AfPoint.TopMid, AfPoint.TopRight, AfPoint.FarLeft, AfPoint.MidLeft, AfPoint.Center,
        AfPoint.MidRight, AfPoint.FarRight, AfPoint.BottomLeft, AfPoint.BottomMid, AfPoint.BottomRight
    ];

    public static double Distance(AfPoint point, double targetU, double targetV, double sensorAspect)
    {
        var (u, v) = Position(point);
        return Math.Sqrt(((u - targetU) * (u - targetU) * sensorAspect * sensorAspect) + ((v - targetV) * (v - targetV)));
    }

    /// <param name="roll">A random draw 0..1; the focus misses when it is below <paramref name="missRate"/> even if the point is on the subject.</param>
    public static Outcome Run(AutoFocusPointSelect select, AfPoint? selected, double targetU, double targetV, double sensorAspect, double roll, double missRate)
    {
        AfPoint point;
        switch (select)
        {
            case AutoFocusPointSelect.Select:
                point = selected ?? AfPoint.Center;
                break;
            case AutoFocusPointSelect.Center:
                point = AfPoint.Center;
                break;
            default:
                // Auto: the camera picks the point nearest the subject if there is one close enough, otherwise the centre.
                point = All.OrderBy(p => Distance(p, targetU, targetV, sensorAspect)).First();
                if (Distance(point, targetU, targetV, sensorAspect) > AutoReach)
                {
                    point = AfPoint.Center;
                }

                break;
        }

        var hit = Distance(point, targetU, targetV, sensorAspect) <= HitRadius && roll >= missRate;
        return new Outcome(point, hit);
    }
}
