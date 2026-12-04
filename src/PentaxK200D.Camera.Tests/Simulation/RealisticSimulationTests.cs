using PentaxK200D.Camera.Services;
using PentaxK200D.Camera.Simulation;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests.Simulation;

/// <summary>
/// The realistic camera simulator: the exposure arithmetic, the autofocus model and - measured on the rendered pixels, not by eye - that the
/// camera's settings visibly change the picture the way they would on a body (brightness, ISO noise, defocus, focus miss, shake, white
/// balance, dust, hot pixels, orientation). The JPEG/EXIF output is checked against the real analysis pipeline in the Analysis tests.
/// </summary>
public sealed class RealisticSimulationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "k200d-sim-real-" + Guid.NewGuid().ToString("N"));

    public RealisticSimulationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // Temp folder: best effort.
        }
    }

    // ---- exposure arithmetic ---------------------------------------------------------------------------------------

    [Fact]
    public void Ev_of_a_shutter_aperture_pair_is_log2_of_N_squared_over_t()
    {
        Assert.Equal(Math.Log2(5.6 * 5.6 * 125), ExposureModel.EvOf(1.0 / 125, 5.6), 6);
        Assert.Equal(0, ExposureModel.EvOf(1, 1), 6);
        Assert.Equal(1, ExposureModel.EvOf(1, Math.Sqrt(2)), 6);                  // one stop smaller aperture at 1 s
    }

    [Fact]
    public void The_meter_weighs_subject_and_background_by_metering_mode()
    {
        Assert.Equal(9.5, ExposureModel.Meter(AeMetering.Spot, 9.5, 13), 9);
        Assert.Equal((0.55 * 9.5) + (0.45 * 13), ExposureModel.Meter(AeMetering.Multi, 9.5, 13), 9);
        Assert.True(ExposureModel.Meter(AeMetering.Spot, 9.5, 13) < ExposureModel.Meter(AeMetering.Center, 9.5, 13));
        Assert.True(ExposureModel.Meter(AeMetering.Center, 9.5, 13) < ExposureModel.Meter(AeMetering.Multi, 9.5, 13));
    }

    [Fact]
    public void Aperture_priority_picks_the_shutter_for_the_metered_light_and_follows_compensation_and_iso()
    {
        var neutral = ExposureModel.Resolve(ExposureMode.AperturePriority, 1.0 / 125, 4, 100, 0, 12);
        Assert.Equal(4, neutral.Aperture);
        Assert.Equal(16 / Math.Pow(2, 12), neutral.Shutter, 9);                    // t = N^2 / 2^EV
        Assert.Equal(0, ExposureModel.OverStops(12, neutral), 6);                  // a region metered at 12 EV is exposed exactly

        var plusOne = ExposureModel.Resolve(ExposureMode.AperturePriority, 1.0 / 125, 4, 100, 1, 12);
        Assert.Equal(neutral.Shutter * 2, plusOne.Shutter, 9);                     // +1 EV compensation = twice the light
        Assert.Equal(1, ExposureModel.OverStops(12, plusOne), 6);

        var iso400 = ExposureModel.Resolve(ExposureMode.AperturePriority, 1.0 / 125, 4, 400, 0, 12);
        Assert.Equal(neutral.Shutter / 4, iso400.Shutter, 9);                      // ISO 400 allows a four times shorter shutter
        Assert.Equal(0, ExposureModel.OverStops(12, iso400), 6);
    }

    [Fact]
    public void Shutter_priority_picks_the_aperture_and_manual_keeps_the_users_values_and_so_can_mis_expose()
    {
        var tv = ExposureModel.Resolve(ExposureMode.ShutterPriority, 1.0 / 250, 99, 100, 0, 12);
        Assert.Equal(1.0 / 250, tv.Shutter, 9);
        Assert.Equal(Math.Sqrt(Math.Pow(2, 12) / 250), tv.Aperture, 6);
        Assert.Equal(0, ExposureModel.OverStops(12, tv), 6);

        var manual = ExposureModel.Resolve(ExposureMode.Manual, 1.0 / 60, 8, 100, 5, 12);   // compensation is ignored in M
        Assert.Equal((1.0 / 60, 8.0, 100), (manual.Shutter, manual.Aperture, manual.Iso));
        Assert.True(ExposureModel.OverStops(12, manual) > 0, "1/60 at f/8 is brighter than EV 12 needs");
    }

    [Fact]
    public void Program_mode_hits_the_target_and_opens_up_in_dim_light()
    {
        var bright = ExposureModel.Resolve(ExposureMode.Program, 1.0 / 125, 5.6, 100, 0, 14);
        var dim = ExposureModel.Resolve(ExposureMode.Program, 1.0 / 125, 5.6, 100, 0, 7);
        Assert.Equal(14, bright.Ev, 6);
        Assert.Equal(7, dim.Ev, 6);
        Assert.True(dim.Aperture < bright.Aperture);
    }

    [Fact]
    public void Limits_clamp_the_exposure_and_report_it()
    {
        var tooDark = ExposureModel.Resolve(ExposureMode.AperturePriority, 1, 22, 100, 0, 0);
        Assert.True(tooDark.ShutterClamped);
        Assert.Equal(ExposureModel.ShutterSlowest, tooDark.Shutter);
        Assert.True(ExposureModel.OverStops(0, tooDark) < 0, "the frame is under-exposed when the camera runs out of shutter");

        var tooBright = ExposureModel.Resolve(ExposureMode.AperturePriority, 1, 1.7, 100, 0, 18);
        Assert.True(tooBright.ShutterClamped);
        Assert.Equal(ExposureModel.ShutterFastest, tooBright.Shutter);
    }

    [Theory]
    [InlineData(1.0 / 125, "1/125")]
    [InlineData(1.0 / 4000, "1/4000")]
    [InlineData(2.0, "2")]
    [InlineData(0.5, "1/2")]
    [InlineData(30.0, "30")]
    public void Shutter_text_matches_the_real_services_style(double seconds, string expected) =>
        Assert.Equal(expected, ExposureModel.FormatShutter(seconds));

    // ---- autofocus and orientation ---------------------------------------------------------------------------------

    [Fact]
    public void Auto_af_picks_the_point_on_the_subject_while_centre_af_misses_an_off_centre_face()
    {
        // Portrait: the eyes are at 34 % of the height - the centre point (50 %) is on the chest, TopMid (38 %) is on the face.
        var auto = FocusModel.Run(AutoFocusPointSelect.Auto, null, 0.5, 0.34, 1.5, roll: 1, missRate: 0);
        Assert.Equal(AfPoint.TopMid, auto.Point);
        Assert.True(auto.Hit);

        var center = FocusModel.Run(AutoFocusPointSelect.Center, null, 0.5, 0.34, 1.5, 1, 0);
        Assert.Equal(AfPoint.Center, center.Point);
        Assert.False(center.Hit);

        Assert.True(FocusModel.Run(AutoFocusPointSelect.Select, AfPoint.TopMid, 0.5, 0.34, 1.5, 1, 0).Hit);
        Assert.False(FocusModel.Run(AutoFocusPointSelect.Select, AfPoint.FarRight, 0.5, 0.34, 1.5, 1, 0).Hit);
        Assert.False(FocusModel.Run(AutoFocusPointSelect.Auto, null, 0.5, 0.34, 1.5, roll: 0.05, missRate: 0.1).Hit);   // a random miss
        Assert.False(FocusModel.Run(AutoFocusPointSelect.Auto, null, 0.05, 0.92, 1.5, 1, 0).Hit);                          // nothing near
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(8)]
    public void Scene_and_sensor_positions_round_trip_for_every_camera_orientation(int orientation)
    {
        var aspect = OrientationMap.IsPortrait(orientation) ? 1 / 1.5 : 1.5;
        var (ud, vd) = (0.3, 0.7);
        var (u, v) = OrientationMap.SceneToSensor((ud - 0.5) * aspect, vd, orientation);
        var (backU, backV) = OrientationMap.SensorToDisplay(u, v, orientation);
        Assert.Equal(ud, backU, 9);
        Assert.Equal(vd, backV, 9);
        Assert.InRange(u, 0, 1);
        Assert.InRange(v, 0, 1);
    }

    // ---- the rendered picture --------------------------------------------------------------------------------------

    private static ShotParameters P(
        SimScene scene = SimScene.Portrait, int width = 192, double shutter = 1.0 / 125, double aperture = 5.6, int iso = 100,
        double subjectOver = 0, double backgroundOver = 0, bool hit = true, bool tripod = true, int orientation = 1,
        int? cameraK = null, JpegImageTone tone = JpegImageTone.Natural, IReadOnlyList<DustSpot>? dust = null,
        IReadOnlyList<HotPixel>? hot = null, int seed = 1, double roll = 0)
    {
        var height = (int)Math.Round(width * 2 / 3.0);
        return new ShotParameters
        {
            Scene = scene, Width = width, Height = height, Shutter = shutter, Aperture = aperture, Iso = iso,
            SubjectOverStops = subjectOver, BackgroundOverStops = backgroundOver, FocusHit = hit, Tripod = tripod,
            Orientation = orientation, CameraColorTempK = cameraK, Tone = tone, Dust = dust ?? [], HotPixels = hot ?? [], Seed = seed,
            RollDegrees = roll,
            Exif = new ExifInfo(orientation, shutter, aperture, iso, 0, 50, false, 5, 2, false, false, new DateTime(2026, 11, 20), width, height)
        };
    }

    private static double Luma(byte[] rgb, int i) => (0.299 * rgb[i]) + (0.587 * rgb[i + 1]) + (0.114 * rgb[i + 2]);

    private static IEnumerable<int> Region(int w, int h, double x0, double y0, double x1, double y1)
    {
        for (var y = (int)(y0 * h); y < (int)(y1 * h); y++)
        {
            for (var x = (int)(x0 * w); x < (int)(x1 * w); x++)
            {
                yield return ((y * w) + x) * 3;
            }
        }
    }

    private static double MeanLuma(byte[] rgb, int w, int h, double x0 = 0, double y0 = 0, double x1 = 1, double y1 = 1) =>
        Region(w, h, x0, y0, x1, y1).Average(i => Luma(rgb, i));

    private static double Std(byte[] rgb, int w, int h, double x0, double y0, double x1, double y1)
    {
        var values = Region(w, h, x0, y0, x1, y1).Select(i => Luma(rgb, i)).ToArray();
        var mean = values.Average();
        return Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / values.Length);
    }

    /// <summary>Mean absolute luma difference between neighbouring pixels: high for sharp detail, low when blurred.</summary>
    private static double Sharpness(byte[] rgb, int w, int h, double x0, double y0, double x1, double y1)
    {
        double sum = 0;
        var count = 0;
        for (var y = (int)(y0 * h); y < (int)(y1 * h) - 1; y++)
        {
            for (var x = (int)(x0 * w); x < (int)(x1 * w) - 1; x++)
            {
                var i = ((y * w) + x) * 3;
                sum += Math.Abs(Luma(rgb, i) - Luma(rgb, i + 3)) + Math.Abs(Luma(rgb, i) - Luma(rgb, i + (w * 3)));
                count++;
            }
        }

        return sum / count;
    }

    [Fact]
    public void More_exposure_makes_the_picture_brighter_and_clips_highlights()
    {
        double Mean(double over) => MeanLuma(Render(P(subjectOver: over, backgroundOver: over)), 192, 128);
        Assert.True(Mean(-2) < Mean(0));
        Assert.True(Mean(0) < Mean(2));
        Assert.True(Mean(2) < Mean(5) + 0.5);

        var blown = Render(P(subjectOver: 6, backgroundOver: 6));
        var clipped = Region(192, 128, 0, 0, 1, 1).Count(i => blown[i] >= 250 && blown[i + 1] >= 250 && blown[i + 2] >= 250) / (192.0 * 128);
        Assert.True(clipped > 0.5, $"clipped share {clipped:P0}");
    }

    [Fact]
    public void High_iso_adds_noise_that_differs_from_frame_to_frame()
    {
        // Two renders of the same scene with different seeds differ only by sensor noise, whatever texture the scene has.
        static double NoiseOf(int iso)
        {
            var a = Render(P(iso: iso, seed: 1));
            var b = Render(P(iso: iso, seed: 2));
            return Region(192, 128, 0.0, 0.0, 0.3, 0.3).Average(i => Math.Abs(Luma(a, i) - Luma(b, i)));
        }

        var low = NoiseOf(100);
        var high = NoiseOf(1600);
        Assert.True(high > 3 * low, $"noise at ISO 100 = {low:F2}, at ISO 1600 = {high:F2}");
    }

    [Fact]
    public void A_wide_aperture_blurs_the_far_layer_and_a_focus_miss_blurs_the_subject()
    {
        const int w = 768;
        const int h = 512;

        // Portrait, eye region: sharp when autofocus lands on the face, soft when it misses.
        var hit = Sharpness(Render(P(width: w, aperture: 2, hit: true)), w, h, 0.40, 0.30, 0.60, 0.38);
        var miss = Sharpness(Render(P(width: w, aperture: 2, hit: false)), w, h, 0.40, 0.30, 0.60, 0.38);
        Assert.True(hit > 1.5 * miss, $"eye sharpness hit {hit:F2} vs miss {miss:F2}");

        // Landscape focuses on the far horizon: the near rocks are softened at f/2.8 but stay sharp at f/22.
        var rocksWide = Sharpness(Render(P(SimScene.Landscape, w, aperture: 2.8, hit: true)), w, h, 0.0, 0.88, 1.0, 1.0);
        var rocksNarrow = Sharpness(Render(P(SimScene.Landscape, w, aperture: 22, hit: true)), w, h, 0.0, 0.88, 1.0, 1.0);
        Assert.True(rocksNarrow > rocksWide, $"rocks f/22 {rocksNarrow:F2} vs f/2.8 {rocksWide:F2}");
    }

    [Fact]
    public void A_slow_handheld_shutter_smears_the_picture_but_a_tripod_does_not()
    {
        const int w = 768;
        const int h = 512;
        var steady = Sharpness(Render(P(SimScene.Landscape, w, shutter: 1.0 / 8, tripod: true)), w, h, 0, 0, 1, 1);
        var shaky = Sharpness(Render(P(SimScene.Landscape, w, shutter: 1.0 / 8, tripod: false)), w, h, 0, 0, 1, 1);
        var fastHandheld = Sharpness(Render(P(SimScene.Landscape, w, shutter: 1.0 / 500, tripod: false)), w, h, 0, 0, 1, 1);
        Assert.True(shaky < 0.8 * steady, $"shaky {shaky:F2} vs steady {steady:F2}");
        Assert.True(fastHandheld > 0.95 * steady, "a fast shutter freezes shake even handheld");
    }

    [Fact]
    public void A_wrong_white_balance_tints_the_picture_and_auto_follows_the_light()
    {
        static double BlueOverRed(byte[] rgb)
        {
            double r = 0, b = 0;
            for (var i = 0; i < rgb.Length; i += 3) { r += rgb[i]; b += rgb[i + 2]; }
            return b / r;
        }

        var auto = BlueOverRed(Render(P(cameraK: null)));
        var tungsten = BlueOverRed(Render(P(cameraK: 3000)));        // tungsten WB on a daylight scene: blue cast
        var shade = BlueOverRed(Render(P(cameraK: 8000)));           // shade WB: warm cast
        Assert.True(tungsten > auto * 1.15, $"tungsten {tungsten:F2} vs auto {auto:F2}");
        Assert.True(shade < auto * 0.95, $"shade {shade:F2} vs auto {auto:F2}");
    }

    [Fact]
    public void Monochrome_tone_removes_colour_and_vibrant_adds_it()
    {
        static double Chroma(byte[] rgb)
        {
            double sum = 0;
            for (var i = 0; i < rgb.Length; i += 3) { sum += Math.Abs(rgb[i] - rgb[i + 2]); }
            return sum / (rgb.Length / 3.0);
        }

        var mono = Chroma(Render(P(tone: JpegImageTone.Monochrome)));
        var natural = Chroma(Render(P(tone: JpegImageTone.Natural)));
        var vibrant = Chroma(Render(P(tone: JpegImageTone.Vibrant)));
        Assert.True(mono < 3, $"monochrome chroma {mono:F2}");
        Assert.True(vibrant > natural);
    }

    [Fact]
    public void A_camera_held_vertically_stores_the_scene_sideways_with_exif_orientation()
    {
        // Landscape: bright sky at the top, dark rocks at the bottom of the upright picture.
        double Left(byte[] f) => MeanLuma(f, 192, 128, 0.0, 0.2, 0.15, 0.8);
        double Right(byte[] f) => MeanLuma(f, 192, 128, 0.85, 0.2, 1.0, 0.8);
        double Top(byte[] f) => MeanLuma(f, 192, 128, 0.2, 0.0, 0.8, 0.15);
        double Bottom(byte[] f) => MeanLuma(f, 192, 128, 0.2, 0.85, 0.8, 1.0);

        var upright = Render(P(SimScene.Landscape, orientation: 1));
        var cw = Render(P(SimScene.Landscape, orientation: 6));
        var ccw = Render(P(SimScene.Landscape, orientation: 8));

        Assert.Equal(upright.Length, cw.Length);                        // a vertically held camera still stores a landscape frame
        Assert.True(Top(upright) > Bottom(upright) + 20, "orientation 1: sky on top");
        Assert.True(Left(cw) > Right(cw) + 20, "orientation 6 (rotate 90 deg CW to display): the stored left edge is the displayed top");
        Assert.True(Right(ccw) > Left(ccw) + 20, "orientation 8 (rotate 90 deg CCW to display): the stored right edge is the displayed top");
    }

    [Fact]
    public void Dust_shows_only_at_small_apertures_in_the_same_place_every_time_and_hot_pixels_in_long_exposures()
    {
        DustSpot[] dust = [new(0.5, 0.5, 6, 0.9)];
        var clean = Render(P(aperture: 22));
        var dusty = Render(P(aperture: 22, dust: dust));
        var wideClean = Render(P(aperture: 2.8));
        var wideDusty = Render(P(aperture: 2.8, dust: dust));

        var centre = ((64 * 192) + 96) * 3;
        Assert.True(Luma(dusty, centre) < 0.8 * Luma(clean, centre), "dust darkens the centre at f/22");
        Assert.Equal(wideClean, wideDusty);                                          // invisible at f/2.8

        HotPixel[] hot = [new(0.05, 0.95)];
        var noHot = Render(P(shutter: 2));
        var withHot = Render(P(shutter: 2, hot: hot));
        var spot = ((int)(0.95 * 128) * 192 + (int)(0.05 * 192)) * 3;
        Assert.True(Luma(withHot, spot) > 130 && Luma(withHot, spot) > Luma(noHot, spot) + 25, $"hot {Luma(withHot, spot):F0} vs plain {Luma(noHot, spot):F0}");
        Assert.Equal(Render(P(shutter: 1.0 / 125)), Render(P(shutter: 1.0 / 125, hot: hot)));   // no hot pixels in a short exposure
    }

    [Fact]
    public void Rendering_is_deterministic_for_a_seed_and_differs_between_seeds()
    {
        Assert.Equal(Render(P(iso: 800, seed: 5)), Render(P(iso: 800, seed: 5)));
        Assert.NotEqual(Render(P(iso: 800, seed: 5)), Render(P(iso: 800, seed: 6)));
    }

    [Fact]
    public void The_jpeg_has_a_valid_envelope_and_carries_exif()
    {
        var jpeg = FrameRenderer.Render(P(shutter: 1.0 / 60, aperture: 4, iso: 400));
        Assert.True(ImageSignature.IsValid(CaptureFileFormat.Jpeg, jpeg, out _));
        var text = System.Text.Encoding.Latin1.GetString(jpeg, 0, 400);
        Assert.Contains("Exif", text);
        Assert.Contains("PENTAX", text);
    }

    /// <summary>Developer aid, not a check: with K200D_SIM_DUMP=&lt;folder&gt; writes a gallery of rendered frames (exposure, focus miss, back light,
    /// ISO, shake, white balance, dust, orientation) so the look of the simulator can be judged by eye. Does nothing otherwise.</summary>
    [Fact]
    public void Gallery_for_visual_checks()
    {
        var folder = Environment.GetEnvironmentVariable("K200D_SIM_DUMP");
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        Directory.CreateDirectory(folder);
        DustSpot[] dust = [new(0.3, 0.2, 6, 0.9), new(0.7, 0.35, 5, 0.8), new(0.55, 0.15, 7, 0.9)];
        var shots = new (string Name, ShotParameters Params)[]
        {
            ("01_portrait_ok", P(SimScene.Portrait, 768, aperture: 2.8)),
            ("02_portrait_focus_miss", P(SimScene.Portrait, 768, aperture: 2.0, hit: false)),
            ("03_backlit_multi_underexposed_face", P(SimScene.BacklitPortrait, 768, aperture: 4, subjectOver: -1.6, backgroundOver: 1.9)),
            ("04_backlit_spot_blown_window", P(SimScene.BacklitPortrait, 768, aperture: 4, subjectOver: 0, backgroundOver: 3.5)),
            ("05_product", P(SimScene.Product, 768, aperture: 8, subjectOver: 0, backgroundOver: 1.3)),
            ("06_landscape_roll", P(SimScene.Landscape, 768, aperture: 11, subjectOver: -0.7, backgroundOver: 0.8, roll: 2.1)),
            ("07_lowlight_iso1600_handheld", P(SimScene.LowLight, 768, shutter: 1.0 / 15, aperture: 1.7, iso: 1600, tripod: false, cameraK: 5500)),
            ("08_landscape_dust_f22", P(SimScene.Landscape, 768, aperture: 22, dust: dust)),
            ("09_portrait_vertical_exif6", P(SimScene.Portrait, 768, aperture: 2.8, orientation: 6)),
            ("10_portrait_wrong_wb_tungsten", P(SimScene.Portrait, 768, aperture: 2.8, cameraK: 3000)),
        };
        foreach (var (name, parameters) in shots)
        {
            File.WriteAllBytes(Path.Combine(folder, name + ".jpg"), FrameRenderer.Render(parameters));
        }
    }

    private static byte[] Render(ShotParameters p) => FrameRenderer.RenderRgb(p);

    // ---- the service in realistic mode -----------------------------------------------------------------------------

    private SimulatedCameraService Camera(SimulatorControl? control = null, double rawMegabytes = 0.5) =>
        new(new SimulationOptions { SpeedFactor = 0, FrameWidth = 192, RawMegabytes = rawMegabytes, Control = control ?? new SimulatorControl() });

    private CaptureRequest Shot(string prefix = "shot", CaptureFileFormat? format = null, bool companion = false) =>
        new() { OutputDirectory = _dir, OutputFilePrefix = prefix, FileFormat = format, SaveJpegCompanion = companion };

    private static int Denominator(string? shutter)
    {
        Assert.StartsWith("1/", shutter);
        return int.Parse(shutter![2..], System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task Status_values_follow_the_light_the_mode_and_the_compensation()
    {
        var control = new SimulatorControl();
        using var camera = Camera(control);
        camera.Control.Dial = ModeDial.AperturePriority;
        await camera.ApplySettingsAsync(new CameraSettingsUpdate { Aperture = "4", Iso = "100", ExposureCompensation = "0" });
        var normal = Denominator((await camera.GetStatusAsync()).CurrentShutterSpeed);

        control.AmbientEv = 2;                                                      // two stops brighter: four times faster
        var brighter = Denominator((await camera.GetStatusAsync()).CurrentShutterSpeed);
        Assert.InRange(brighter / (double)normal, 3.6, 4.4);

        control.AmbientEv = 0;
        await camera.ApplySettingsAsync(new CameraSettingsUpdate { ExposureCompensation = "+1" });
        var compensated = Denominator((await camera.GetStatusAsync()).CurrentShutterSpeed);
        Assert.InRange(normal / (double)compensated, 1.8, 2.2);                    // +1 EV: twice the exposure time

        var status = await camera.GetStatusAsync();
        Assert.Equal("4", status.CurrentAperture);
        Assert.Equal("100", status.CurrentIso);
    }

    [Fact]
    public async Task Spot_metering_a_backlit_face_exposes_longer_than_multi_segment()
    {
        var control = new SimulatorControl { Scene = SimScene.BacklitPortrait };
        using var camera = Camera(control);
        camera.Control.Dial = ModeDial.AperturePriority;
        await camera.ApplySettingsAsync(new CameraSettingsUpdate { Aperture = "4", AeMetering = AeMetering.Multi });
        var multi = Denominator((await camera.GetStatusAsync()).CurrentShutterSpeed);
        await camera.ApplySettingsAsync(new CameraSettingsUpdate { AeMetering = AeMetering.Spot });
        var spot = Denominator((await camera.GetStatusAsync()).CurrentShutterSpeed);
        Assert.True(spot < multi / 2, $"spot 1/{spot} should be much slower than multi 1/{multi}");
    }

    [Fact]
    public async Task Ae_lock_holds_the_reading_while_the_light_changes()
    {
        var control = new SimulatorControl();
        using var camera = Camera(control);
        camera.Control.Dial = ModeDial.AperturePriority;
        await camera.ApplySettingsAsync(new CameraSettingsUpdate { Aperture = "4" });
        await camera.SetAeLockAsync(true);
        var locked = (await camera.GetStatusAsync()).CurrentShutterSpeed;
        control.AmbientEv = 3;
        Assert.Equal(locked, (await camera.GetStatusAsync()).CurrentShutterSpeed);

        await camera.SetAeLockAsync(false);
        Assert.NotEqual(locked, (await camera.GetStatusAsync()).CurrentShutterSpeed);
    }

    [Fact]
    public async Task A_capture_renders_a_valid_jpeg_whose_settings_follow_the_camera()
    {
        using var camera = Camera();
        camera.Control.Dial = ModeDial.Manual;
        await camera.ApplySettingsAsync(new CameraSettingsUpdate { ShutterSpeed = "1/60", Aperture = "4", Iso = "400" });
        var result = await camera.CaptureAsync(Shot());

        Assert.True(result.Success, result.ErrorMessage);
        var bytes = await File.ReadAllBytesAsync(result.FilePath!);
        Assert.True(ImageSignature.IsValid(CaptureFileFormat.Jpeg, bytes, out _));
        Assert.True(bytes.Length > 4000, "a rendered picture is a real image, not a stub");
        Assert.Equal("1/60", result.Status!.CurrentShutterSpeed);
        Assert.Equal("400", result.Status.CurrentIso);
    }

    [Fact]
    public async Task A_raw_shot_without_a_sample_writes_a_placeholder_of_realistic_size_and_a_companion_gives_the_preview()
    {
        using var camera = Camera(rawMegabytes: 0.5);
        var raw = await camera.CaptureAsync(Shot("r", CaptureFileFormat.Pef));
        Assert.True(raw.Success, raw.ErrorMessage);
        Assert.EndsWith(".pef", raw.FilePath);
        Assert.Equal(524288, new FileInfo(raw.FilePath!).Length);
        Assert.True(ImageSignature.IsValid(CaptureFileFormat.Pef, File.ReadAllBytes(raw.FilePath!), out _));
        Assert.Null(raw.CompanionFilePath);

        var pair = await camera.CaptureAsync(Shot("p", CaptureFileFormat.Pef, companion: true));
        Assert.True(pair.Success, pair.ErrorMessage);
        Assert.EndsWith(".jpg", pair.CompanionFilePath);
        Assert.True(ImageSignature.IsValid(CaptureFileFormat.Jpeg, File.ReadAllBytes(pair.CompanionFilePath!), out _));
    }

    [Fact]
    public async Task In_the_dark_AF_S_refuses_to_fire_and_AF_C_shoots_out_of_focus()
    {
        var control = new SimulatorControl { Scene = SimScene.LowLight, AmbientEv = -3 };
        using var camera = Camera(control);

        var refused = await camera.CaptureAsync(Shot());
        Assert.False(refused.Success);
        Assert.Equal(CameraFailureKind.Refused, CameraFailureClassifier.Classify(refused.ErrorMessage));
        Assert.Empty(Directory.GetFiles(_dir));

        await camera.ApplySettingsAsync(new CameraSettingsUpdate { AutoFocusMode = AutoFocusMode.AfC });
        Assert.True((await camera.CaptureAsync(Shot())).Success);
    }

    [Fact]
    public async Task Pressing_the_shutter_on_the_body_leaves_a_frame_in_the_buffer_for_Import()
    {
        var control = new SimulatorControl();
        using var camera = Camera(control);
        control.ShootOnBody();
        control.ShootOnBody();

        Assert.Equal(2, (await camera.GetStatusAsync()).PendingBuffers);
        var import = await camera.ImportPendingFramesAsync(new ImportRequest { OutputDirectory = _dir });
        Assert.True(import.Success);
        Assert.Equal(2, import.Frames.Count);
        Assert.All(import.Frames, f => Assert.True(ImageSignature.IsValid(CaptureFileFormat.Jpeg, File.ReadAllBytes(f.FilePath), out _)));
        Assert.Equal(0, (await camera.GetStatusAsync()).PendingBuffers);
    }

    [Fact]
    public async Task Pulling_the_cable_fails_every_call_like_a_lost_link_until_it_is_put_back()
    {
        var control = new SimulatorControl();
        using var camera = Camera(control);
        control.LinkDown = true;

        var status = await camera.GetStatusAsync();
        Assert.False(status.IsConnected);
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(status.RawText));
        var capture = await camera.CaptureAsync(Shot());
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(capture.ErrorMessage));

        control.LinkDown = false;
        Assert.True((await camera.GetStatusAsync()).IsConnected);
        Assert.True((await camera.CaptureAsync(Shot())).Success);
    }

    [Fact]
    public async Task A_fault_queued_in_the_control_hits_exactly_the_next_capture()
    {
        var control = new SimulatorControl();
        using var camera = Camera(control);
        control.FailNext(FaultKind.Corrupt);
        Assert.Equal(1, control.QueuedFaults);

        var first = await camera.CaptureAsync(Shot());
        Assert.False(first.Success);
        Assert.Contains("failed the file check", first.ErrorMessage);
        Assert.Equal(0, control.QueuedFaults);
        Assert.True((await camera.CaptureAsync(Shot())).Success);
        Assert.Equal(1, camera.PendingFrames);                                       // the corrupted frame is still in the camera
    }

    [Fact]
    public async Task Autofocus_reports_the_point_it_used_and_a_centre_point_misses_the_face_in_the_picture()
    {
        using var camera = Camera();
        await camera.ApplySettingsAsync(new CameraSettingsUpdate());
        await camera.SetAfPointSelectAsync(AutoFocusPointSelect.Center);
        Assert.True(await camera.TriggerAutoFocusAsync());
        Assert.Equal(AfPoint.Center, (await camera.GetStatusAsync()).FocusedAfPointValue);

        await camera.SetAfPointSelectAsync(AutoFocusPointSelect.Auto);
        Assert.True(await camera.TriggerAutoFocusAsync());
        Assert.Equal(AfPoint.TopMid, (await camera.GetStatusAsync()).FocusedAfPointValue);   // the point on the portrait's face
    }

    [Fact]
    public async Task The_control_changes_the_scene_and_the_orientation_of_the_next_shot()
    {
        var control = new SimulatorControl();
        using var camera = Camera(control);
        var upright = await camera.CaptureAsync(Shot("a"));

        control.Scene = SimScene.Product;
        control.RotationDegrees = 90;
        var vertical = await camera.CaptureAsync(Shot("b"));

        Assert.NotEqual(File.ReadAllBytes(upright.FilePath!), File.ReadAllBytes(vertical.FilePath!));
        Assert.Equal(6, control.ExifOrientation);
        control.RotationDegrees = 270;
        Assert.Equal(8, control.ExifOrientation);
        control.RotationDegrees = 45;                                               // not a valid camera rotation: back to landscape
        Assert.Equal(1, control.ExifOrientation);
    }
}
