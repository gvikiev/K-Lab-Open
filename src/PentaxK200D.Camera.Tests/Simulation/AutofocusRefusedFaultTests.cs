using PentaxK200D.Camera.Services;
using PentaxK200D.Camera.Simulation;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests.Simulation;

/// <summary>2 Dec 2026: the simulator can refuse the autofocus half-press like the real body did on 1 Dec (S1 = 0x82 after ~2 s), with the
/// marker the real service adds, so the "did not focus" wording is reachable without a camera (sim-stability scenario Debt).</summary>
public sealed class AutofocusRefusedFaultTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "k200d-afref-" + Guid.NewGuid().ToString("N"));

    public AutofocusRefusedFaultTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static SimulatedCameraService Simulator() => new(new SimulationOptions
    {
        SpeedFactor = 0, Rendering = RenderingMode.Static, Faults = FaultScript.Parse("afrefused@1")
    });

    [Fact]
    public async Task ARefusedAutofocusSaysTheCameraCouldNotFocusAndStaysARefusal()
    {
        using var simulator = Simulator();

        var result = await simulator.CaptureAsync(new CaptureRequest { OutputDirectory = _dir, AutoFocusBeforeShot = true, FileFormat = CaptureFileFormat.Jpeg });

        Assert.False(result.Success);
        Assert.Contains(CameraErrorText.AutofocusPressMarker, result.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(CameraFailureKind.Refused, CameraFailureClassifier.Classify(result.ErrorMessage));
        Assert.Contains("did not focus", CameraErrorText.ForPhotographer(result.ErrorMessage!), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAutofocusTheSameFaultIsTheGenericRefusal()
    {
        using var simulator = Simulator();

        var result = await simulator.CaptureAsync(new CaptureRequest { OutputDirectory = _dir, AutoFocusBeforeShot = false, FileFormat = CaptureFileFormat.Jpeg });

        Assert.False(result.Success);
        Assert.DoesNotContain(CameraErrorText.AutofocusPressMarker, result.ErrorMessage, StringComparison.Ordinal);
    }
}
