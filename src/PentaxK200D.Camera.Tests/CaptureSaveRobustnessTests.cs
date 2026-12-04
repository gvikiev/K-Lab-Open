using Pentax.Pslr.Protocol;
using Pentax.Pslr.Transport;
using PentaxK200D.Camera.Services;
using PentaxK200D.Camera.Tests.Sessions;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests;

/// <summary>
/// Review of the capture path, 20 Nov 2026: once a frame is on disk, nothing that follows may turn it into a failure, a
/// cancelled write leaves no ".part" behind, and a write error is not mistaken for a file-name race.
/// </summary>
public sealed class CaptureSaveRobustnessTests
{
    [Fact]
    public async Task ACancelledWrite_LeavesNoPartFile()
    {
        using var dir = new TempDirectory();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PentaxPslrCameraService.WriteCapturedFileAsync(dir.Path, "IMGP0001", "pef", new byte[1024], cancelled.Token));

        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public async Task AnotherWritersPartFile_IsLeftAlone_AndTheNextNameIsUsed()
    {
        using var dir = new TempDirectory();
        var foreign = Path.Combine(dir.Path, "IMGP0001.jpg.part");
        File.WriteAllText(foreign, "still being written by someone else");

        var path = await PentaxPslrCameraService.WriteCapturedFileAsync(dir.Path, "IMGP0001", "jpg", [1, 2, 3], CancellationToken.None);

        Assert.Equal(Path.Combine(dir.Path, "IMGP0001_1.jpg"), path);
        Assert.Equal("still being written by someone else", File.ReadAllText(foreign));
    }

    [Fact]
    public async Task AfterTheFileIsSaved_AFailedBufferDelete_IsAWarningNotAFailure()
    {
        var (status, warning) = await PentaxPslrCameraService.FinishAfterSaveAsync(
            _ => throw new PentaxTransportException("link lost"),
            _ => Task.FromResult(new CameraStatus { IsConnected = true }),
            CancellationToken.None);

        Assert.Null(status);
        Assert.NotNull(warning);
        Assert.Contains("saved", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Import", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AfterTheFileIsSaved_ACancellation_IsAWarningNotAFailure()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var (status, warning) = await PentaxPslrCameraService.FinishAfterSaveAsync(
            ct => Task.FromCanceled(ct),
            _ => Task.FromResult(new CameraStatus { IsConnected = true }),
            cancelled.Token);

        Assert.Null(status);
        Assert.NotNull(warning);
    }

    [Fact]
    public async Task AfterTheFileIsSaved_AFailedStatusRead_KeepsTheDeleteAndWarns()
    {
        var deleted = false;
        var (status, warning) = await PentaxPslrCameraService.FinishAfterSaveAsync(
            _ => { deleted = true; return Task.CompletedTask; },
            _ => throw new PentaxProtocolException("status refused"),
            CancellationToken.None);

        Assert.True(deleted);
        Assert.Null(status);
        Assert.NotNull(warning);
        Assert.DoesNotContain("Import", warning, StringComparison.Ordinal); // the buffer was cleared: nothing to import again
    }

    [Fact]
    public async Task AfterTheFileIsSaved_TheNormalPathReturnsTheStatus()
    {
        var (status, warning) = await PentaxPslrCameraService.FinishAfterSaveAsync(
            _ => Task.CompletedTask,
            _ => Task.FromResult(new CameraStatus { IsConnected = true, CameraModel = "K200D" }),
            CancellationToken.None);

        Assert.Equal("K200D", status!.CameraModel);
        Assert.Null(warning);
    }
}
