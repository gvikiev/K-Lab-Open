using Pentax.Pslr.Diagnostics;
using Pentax.Pslr.Models;
using PentaxK200D.Camera.Services;
using PentaxK200D.Core.Configuration;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests;

/// <summary>
/// 2 Dec 2026: pins what <see cref="PentaxPslrCameraService.CaptureAsync"/> does, command by command and result by result, over
/// <see cref="K200dProtocolFake"/>, before the method (about 480 lines) is cut into stages. Each case records the commands the body
/// received (consecutive repeats as "xN") and the result's fields; the expected text was taken from the code as it was and must not change
/// with a refactor. Nothing here is hardware evidence.
/// </summary>
public sealed class CaptureCharacterizationTests : IDisposable
{
    private static readonly byte[] Raw = [0x4D, 0x4D, 0x00, 0x2A, 1, 2, 3, 4];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 5, 6, 0xFF, 0xD9];

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "k200d-char-" + Guid.NewGuid().ToString("N"));
    private readonly TimeSpan _pollBefore = PentaxPslrCameraService.BufferPollInterval;

    public CaptureCharacterizationTests()
    {
        PentaxPslrCameraService.BufferPollInterval = TimeSpan.FromMilliseconds(1);
        PentaxPslrCameraService.TransientReconnectDelay = TimeSpan.FromMilliseconds(5);
    }

    public void Dispose()
    {
        PentaxPslrCameraService.BufferPollInterval = _pollBefore;
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static PentaxPslrCameraService Service(K200dProtocolFake fake) =>
        new(new FixedOptions(), NullPslrTracer.Instance, () => fake, null);

    private static K200dProtocolFake Body(uint dial, bool frame = true)
    {
        var fake = new K200dProtocolFake().WithDial(dial);
        fake.Refuse.Clear();
        if (frame)
        {
            fake.FrameBitAfterPress = 0x1;
            fake.Images[(0, (uint)PslrBufferType.JpegMax)] = Jpeg;
            fake.Images[(0, (uint)PslrBufferType.Pef)] = Raw;
            fake.Images[(0, (uint)PslrBufferType.Dng)] = Raw;
        }

        return fake;
    }

    private CaptureRequest Request(Action<CaptureRequestShape>? shape = null)
    {
        var s = new CaptureRequestShape { OutputDirectory = _folder };
        shape?.Invoke(s);
        return new CaptureRequest
        {
            OutputDirectory = s.OutputDirectory, OutputFilePrefix = "shot", ShutterSpeed = s.ShutterSpeed, Aperture = s.Aperture, Iso = s.Iso,
            FileFormat = s.FileFormat, AutoFocusBeforeShot = s.AutoFocus, SaveJpegCompanion = s.Companion, BulbDuration = s.Bulb
        };
    }

    private sealed class CaptureRequestShape
    {
        public string OutputDirectory { get; set; } = string.Empty;
        public string? ShutterSpeed { get; set; } = "1/250";
        public string? Aperture { get; set; } = "8";
        public string? Iso { get; set; } = "400";
        public CaptureFileFormat FileFormat { get; set; } = CaptureFileFormat.Jpeg;
        public bool AutoFocus { get; set; }
        public bool Companion { get; set; }
        public TimeSpan? Bulb { get; set; }
    }

    /// <summary>The commands the body received as "GG NN [args]", consecutive repeats collapsed, then the result's fields.</summary>
    private static string Trace(K200dProtocolFake fake, CaptureResult result)
    {
        var lines = new List<string>();
        string? last = null;
        var repeats = 0;
        foreach (var c in fake.Commands)
        {
            var text = $"{c.Group:X2} {c.Number:X2} [{string.Join(",", c.Args)}]";
            if (text == last)
            {
                repeats++;
                continue;
            }

            if (last is not null)
            {
                lines.Add(repeats > 1 ? $"{last} x{repeats}" : last);
            }

            last = text;
            repeats = 1;
        }

        if (last is not null)
        {
            lines.Add(repeats > 1 ? $"{last} x{repeats}" : last);
        }

        lines.Add($"success={result.Success}");
        lines.Add($"error={result.ErrorMessage}");
        lines.Add($"file={(result.FilePath is null ? "-" : Path.GetFileName(result.FilePath))} companion={(result.CompanionFilePath is null ? "-" : Path.GetFileName(result.CompanionFilePath))}");
        lines.Add("outcomes=" + string.Join(";", result.SettingOutcomes.Select(o => $"{o.Field}:{o.Kind}")));
        lines.Add($"raw={result.RawOutput}");
        lines.Add($"afterSave={result.AfterSaveWarning}");
        return string.Join("\n", lines);
    }

    private async Task<string> Run(K200dProtocolFake fake, CaptureRequest request) => Trace(fake, await Service(fake).CaptureAsync(request));

    private static void Same(string expected, string actual, [System.Runtime.CompilerServices.CallerMemberName] string name = "")
    {
        if (Environment.GetEnvironmentVariable("K200D_GOLDEN_DUMP") is { Length: > 0 } dump)
        {
            Directory.CreateDirectory(dump);
            File.WriteAllText(Path.Combine(dump, name + ".txt"), actual);
            return;
        }

        Assert.Equal(expected.Replace("\r\n", "\n").Trim(), actual.Replace("\r\n", "\n").Trim());
    }

    [Fact]
    public async Task AJpegInManualWithIsoShutterAndApertureNoAutofocus()
    {
        Same(Golden.JpegManual, await Run(Body(8), Request()));
    }

    [Fact]
    public async Task ARawAndItsJpegWithAutofocusInProgram()
    {
        Same(Golden.RawPairProgram, await Run(Body(0), Request(s => { s.FileFormat = CaptureFileFormat.Pef; s.Companion = true; s.AutoFocus = true; })));
    }

    [Fact]
    public async Task ADngAloneInAperturePriority()
    {
        Same(Golden.DngAv, await Run(Body(5), Request(s => { s.FileFormat = CaptureFileFormat.Dng; s.ShutterSpeed = null; })));
    }

    [Fact]
    public async Task ABulbShotClosesTheShutterAndDownloads()
    {
        Same(Golden.Bulb, await Run(Body(9), Request(s => { s.Bulb = TimeSpan.FromMilliseconds(20); s.ShutterSpeed = null; })));
    }

    [Fact]
    public async Task ARefusedAutofocusHalfPressNamesTheAutofocus()
    {
        var fake = Body(8);
        fake.Refuse.Add((0x10, 0x05));
        Same(Golden.AutofocusRefused, await Run(fake, Request(s => s.AutoFocus = true)));
    }

    [Fact]
    public async Task AShotThatNeverLandsSaysNoFrame()
    {
        Same(Golden.NoFrame, await Run(Body(8, frame: false), Request()));
    }

    [Fact]
    public async Task ABadFrameFailsTheSignatureAndStaysInTheCamera()
    {
        var fake = Body(8);
        fake.Images[(0, (uint)PslrBufferType.JpegMax)] = [1, 2, 3, 4];
        Same(Golden.BadSignature, await Run(fake, Request()));
    }

    [Fact]
    public async Task TheDialOnBulbWithoutABulbTimeIsRefusedBeforeThePress()
    {
        Same(Golden.DialOnBulb, await Run(Body(9), Request()));
    }

    [Fact]
    public async Task ABulbTimeWithTheDialElsewhereIsRefusedBeforeThePress()
    {
        Same(Golden.BulbTimeWrongDial, await Run(Body(8), Request(s => { s.Bulb = TimeSpan.FromMilliseconds(20); s.ShutterSpeed = null; })));
    }

    [Theory]
    [InlineData("abc", "1/250", "8")]
    [InlineData("400", "fast", "8")]
    [InlineData("400", "1/250", "0.1")]
    public async Task InvalidInputIsNamedAndNothingIsSent(string iso, string shutter, string aperture)
    {
        var fake = Body(8);
        var result = await Service(fake).CaptureAsync(Request(s => { s.Iso = iso; s.ShutterSpeed = shutter; s.Aperture = aperture; }));

        Assert.False(result.Success);
        Assert.Empty(fake.Commands);
        Assert.Contains("Invalid", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANeverConfiguredOutputFolderAndANonPositiveBulbAreNamed()
    {
        var fake = Body(8);
        var none = await Service(fake).CaptureAsync(Request(s => s.OutputDirectory = " "));
        var bulb = await Service(fake).CaptureAsync(Request(s => s.Bulb = TimeSpan.Zero));

        Assert.Equal("No output directory configured - set one on the Settings page.", none.ErrorMessage);
        Assert.Equal("Bulb duration must be positive.", bulb.ErrorMessage);
        Assert.Empty(fake.Commands);
    }

    private sealed class FixedOptions : ICameraConnectionOptionsProvider
    {
        public CameraConnectionOptions GetCurrent() => new() { TimeoutSeconds = 15, OutputDirectory = Path.GetTempPath() };
    }

    /// <summary>The expected traces, taken from the code before the capture was cut into stages.</summary>
    private static class Golden
    {
        public const string JpegManual = """
00 01 []
00 00 [1]
00 01 []
00 04 []
00 08 []
00 09 [2]
00 08 []
10 0A [1]
00 08 [] x2
00 09 [1]
18 15 [400,100,1600]
00 09 [2]
00 09 [1]
18 16 [1,250]
00 09 [2]
00 09 [1]
18 17 [8,1,0]
00 09 [2]
00 09 [1]
18 12 [1,0]
00 09 [2]
00 08 []
02 00 []
10 05 [2]
02 00 []
02 01 [0,2,0,0]
04 00 []
04 01 [0]
04 00 []
04 01 [0]
06 00 [0,6]
02 03 [0]
00 08 []
01 01 []
success=True
error=
file=shot.jpg companion=-
outcomes=Shutter:Ignored;ISO:Ignored
raw=Downloaded 6 bytes from buffer #0.
afterSave=
""";
        public const string RawPairProgram = """
00 01 []
00 00 [1]
00 01 []
00 04 []
00 08 []
00 09 [2]
00 08 []
10 0A [1]
00 08 [] x2
00 09 [1]
18 15 [400,100,1600]
00 09 [2]
00 09 [1]
18 12 [1,2]
00 09 [2]
00 09 [1]
18 1F [1,0]
00 09 [2]
00 08 []
10 05 [1]
02 00 []
00 08 []
10 05 [2]
02 00 []
02 01 [0,0,10,0]
04 00 []
04 01 [0]
04 00 []
04 01 [0]
06 00 [0,8]
02 01 [0,2,0,0]
04 00 []
04 01 [0]
04 00 []
04 01 [0]
06 00 [0,6]
02 03 [0]
00 08 []
01 01 []
success=True
error=
file=shot.pef companion=shot.jpg
outcomes=Shutter:Skipped;Aperture:Skipped;ISO:Ignored
raw=Downloaded 8 bytes from buffer #0.
afterSave=
""";
        public const string DngAv = """
00 01 []
00 00 [1]
00 01 []
00 04 []
00 08 []
00 09 [2]
00 08 []
10 0A [1]
00 08 [] x2
00 09 [1]
18 15 [400,100,1600]
00 09 [2]
00 09 [1]
18 17 [8,1,0]
00 09 [2]
00 09 [1]
18 12 [1,1]
00 09 [2]
00 09 [1]
18 1F [1,1]
00 09 [2]
00 08 []
02 00 []
10 05 [2]
02 00 []
02 01 [0,1,10,0]
04 00 []
04 01 [0]
04 00 []
04 01 [0]
06 00 [0,8]
02 03 [0]
00 08 []
01 01 []
success=True
error=
file=shot.dng companion=-
outcomes=ISO:Ignored
raw=Downloaded 8 bytes from buffer #0.
afterSave=
""";
        public const string Bulb = """
00 01 []
00 00 [1]
00 01 []
00 04 []
00 08 []
00 09 [2]
00 08 []
10 0A [1]
00 08 [] x2
00 09 [1]
18 15 [400,100,1600]
00 09 [2]
00 09 [1]
18 17 [8,1,0]
00 09 [2]
00 09 [1]
18 12 [1,0]
00 09 [2]
00 08 []
02 00 []
10 0D [1]
10 05 [2]
10 0D [0]
02 00 []
02 01 [0,2,0,0]
04 00 []
04 01 [0]
04 00 []
04 01 [0]
06 00 [0,6]
02 03 [0]
00 08 []
01 01 []
success=True
error=
file=shot.jpg companion=-
outcomes=ISO:Ignored
raw=Downloaded 6 bytes from buffer #0.
afterSave=
""";
        public const string AutofocusRefused = """
00 01 []
00 00 [1]
00 01 []
00 04 []
00 08 []
00 09 [2]
00 08 []
10 0A [1]
00 08 [] x2
00 09 [1]
18 15 [400,100,1600]
00 09 [2]
00 09 [1]
18 16 [1,250]
00 09 [2]
00 09 [1]
18 17 [8,1,0]
00 09 [2]
00 09 [1]
18 12 [1,0]
00 09 [2]
00 08 []
10 05 [1]
00 08 []
10 0A [0]
00 00 [0]
00 01 []
success=False
error=Camera rejected command [10 05] (Shutter): S1=0x83. (autofocus half-press)
file=- companion=-
outcomes=
raw=
afterSave=
""";
        public const string NoFrame = """
00 01 []
00 00 [1]
00 01 []
00 04 []
00 08 []
00 09 [2]
00 08 []
10 0A [1]
00 08 [] x2
00 09 [1]
18 15 [400,100,1600]
00 09 [2]
00 09 [1]
18 16 [1,250]
00 09 [2]
00 09 [1]
18 17 [8,1,0]
00 09 [2]
00 09 [1]
18 12 [1,0]
00 09 [2]
00 08 []
02 00 []
10 05 [2]
02 00 [] x101
00 08 []
success=False
error=Shutter fired, but no new buffer became occupied (camera may have rejected the shot). Check that the camera is not showing a menu or the playback screen, and that nobody is changing its settings during the shot.
file=- companion=-
outcomes=
raw=
afterSave=
""";
        public const string BadSignature = """
00 01 []
00 00 [1]
00 01 []
00 04 []
00 08 []
00 09 [2]
00 08 []
10 0A [1]
00 08 [] x2
00 09 [1]
18 15 [400,100,1600]
00 09 [2]
00 09 [1]
18 16 [1,250]
00 09 [2]
00 09 [1]
18 17 [8,1,0]
00 09 [2]
00 09 [1]
18 12 [1,0]
00 09 [2]
00 08 []
02 00 []
10 05 [2]
02 00 []
02 01 [0,2,0,0]
04 00 []
04 01 [0]
04 00 []
04 01 [0]
06 00 [0,4]
success=False
error=Downloaded 4 bytes failed the Jpeg signature check; the frame was left in the camera buffer rather than saved.
file=- companion=-
outcomes=
raw=
afterSave=
""";
        public const string DialOnBulb = """
00 01 []
00 00 [1]
00 01 []
00 04 []
00 08 []
00 09 [2]
00 08 []
10 0A [1]
00 08 [] x2
00 09 [1]
18 15 [400,100,1600]
00 09 [2]
00 09 [1]
18 17 [8,1,0]
00 09 [2]
00 09 [1]
18 12 [1,0]
00 09 [2]
00 08 []
success=False
error=The camera's exposure-mode dial is on B (Bulb), but no Bulb duration was requested. Refusing to press the shutter - set the exposure mode to Bulb in the app and enter a Bulb time, or turn the dial off B.
file=- companion=-
outcomes=
raw=
afterSave=
""";
        public const string BulbTimeWrongDial = """
00 01 []
00 00 [1]
00 01 []
00 04 []
00 08 []
00 09 [2]
00 08 []
10 0A [1]
00 08 [] x2
00 09 [1]
18 15 [400,100,1600]
00 09 [2]
00 09 [1]
18 17 [8,1,0]
00 09 [2]
00 09 [1]
18 12 [1,0]
00 09 [2]
00 08 []
success=False
error=A Bulb duration was requested, but the camera's exposure-mode dial isn't on B right now (reported mode 8). Refusing to press the shutter - turn the dial to B first.
file=- companion=-
outcomes=
raw=
afterSave=
""";
    }
}
