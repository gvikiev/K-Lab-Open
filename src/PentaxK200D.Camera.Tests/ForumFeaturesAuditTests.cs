using Pentax.Pslr.Diagnostics;
using Pentax.Pslr.Models;
using PentaxK200D.Camera.Services;
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Configuration;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests;

/// <summary>Forum-features audit (28 Nov 2026) F2-F4, over <see cref="K200dProtocolFake"/> - nothing here is hardware
/// evidence.</summary>
public sealed class ForumFeaturesAuditTests : IDisposable
{
    private static readonly byte[] Raw = [0x4D, 0x4D, 0x00, 0x2A, 1, 2, 3, 4];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 5, 6, 0xFF, 0xD9];

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "k200d-forum-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static PentaxPslrCameraService Service(K200dProtocolFake fake) =>
        new(new FixedOptions(), NullPslrTracer.Instance, () => fake, null);

    private static K200dProtocolFake WithFrames(params (uint Buffer, PslrBufferType Type, byte[] Data)[] images)
    {
        var fake = new K200dProtocolFake().WithDial(8);
        fake.Refuse.Clear();
        foreach (var (buffer, type, data) in images)
        {
            fake.Images[(buffer, (uint)type)] = data;
            fake.BufferMask |= 1u << (int)buffer;
        }

        return fake;
    }

    private Task<ImportResult> Import(K200dProtocolFake fake) => Service(fake).ImportPendingFramesAsync(
        new ImportRequest { OutputDirectory = _folder, OutputFilePrefix = "import", PreferredFormat = CaptureFileFormat.Pef });

    // Diagnostics menu 20 (real body, 2 Dec 2026): the resolution number of the JPEG download is the camera's size index - 1 gave 3008x2000,
    // 2 gave 1824x1216, 3 and up gave the full frame, and 0 the full frame too - so a capture and an import ask for the size index the camera is set to.
    [Theory]
    [InlineData(0, 0u)]
    [InlineData(1, 1u)]
    [InlineData(2, 2u)]
    public async Task ACaptureAsksForTheJpegSizeTheCameraIsSetTo(int sizeIndex, uint expectedNumber)
    {
        var fake = WithFrames();
        fake.Images[(0, (uint)PslrBufferType.JpegMax)] = Jpeg;
        fake.FrameBitAfterPress = 0x1;
        fake.Status[0x7C + 3] = (byte)sizeIndex;
        var previous = PentaxPslrCameraService.BufferPollInterval;
        PentaxPslrCameraService.BufferPollInterval = TimeSpan.FromMilliseconds(1);
        try
        {
            var result = await Service(fake).CaptureAsync(new CaptureRequest { OutputDirectory = _folder, FileFormat = CaptureFileFormat.Jpeg });

            Assert.True(result.Success, result.ErrorMessage);
            var select = fake.Commands.Last(c => c.Group == 0x02 && c.Number == 0x01);
            Assert.Equal(expectedNumber, select.Args[2]);
        }
        finally
        {
            PentaxPslrCameraService.BufferPollInterval = previous;
        }
    }

    [Theory]
    [InlineData(0, 0u)]
    [InlineData(2, 2u)]
    public async Task AnImportAsksForTheJpegSizeTheCameraIsSetTo(int sizeIndex, uint expectedNumber)
    {
        var fake = WithFrames((0, PslrBufferType.JpegMax, Jpeg));
        fake.Status[0x7C + 3] = (byte)sizeIndex;

        var result = await Import(fake);

        Assert.Single(result.Frames);
        var jpegSelect = fake.Commands.Last(c => c.Group == 0x02 && c.Number == 0x01 && c.Args[1] == (uint)PslrBufferType.JpegMax);
        Assert.Equal(expectedNumber, jpegSelect.Args[2]);
    }

    [Fact]
    public async Task ImportSavesTheJpegOfARawFrameBeforeClearingTheBuffer()
    {
        var fake = WithFrames((0, PslrBufferType.Pef, Raw), (0, PslrBufferType.JpegMax, Jpeg));

        var result = await Import(fake);

        Assert.True(result.Success, result.ErrorMessage);
        var frame = Assert.Single(result.Frames);
        Assert.Equal(Path.Combine(_folder, "import.pef"), frame.FilePath);
        Assert.Equal(Path.Combine(_folder, "import.jpg"), frame.CompanionFilePath);
        Assert.Equal(Jpeg, File.ReadAllBytes(frame.CompanionFilePath!));
        Assert.Equal(0u, fake.BufferMask);
    }

    [Fact]
    public async Task ImportOfARawWithoutJpegStillClearsTheBuffer()
    {
        var fake = WithFrames((0, PslrBufferType.Pef, Raw));

        var result = await Import(fake);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Null(Assert.Single(result.Frames).CompanionFilePath);
        Assert.Equal(0u, fake.BufferMask);
    }

    [Fact]
    public async Task EachImportedBufferGetsItsOwnNameSoFilesAreNeverPairedWrongly()
    {
        // A JPEG-only frame, then a RAW+JPEG one: the second's files must not be named after the first's.
        var fake = WithFrames((0, PslrBufferType.JpegMax, Jpeg), (1, PslrBufferType.Pef, Raw), (1, PslrBufferType.JpegMax, Jpeg));

        var result = await Import(fake);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(
            ["import.jpg", "import_1.pef", "import_1.jpg"],
            result.Frames.SelectMany(f => new[] { f.FilePath, f.CompanionFilePath }).OfType<string>().Select(p => Path.GetFileName(p)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0x1u)]
    public async Task ARefusedBulbCloseIsNeverSilent(uint? frameBit)
    {
        var fake = new K200dProtocolFake().WithDial(9);
        fake.RefuseBulbClose = true;
        fake.FrameBitAfterPress = frameBit;
        if (frameBit is not null)
        {
            fake.Refuse.Clear();
            fake.Images[(0, (uint)PslrBufferType.JpegMax)] = Jpeg;
        }

        var previous = PentaxPslrCameraService.BufferPollInterval;
        PentaxPslrCameraService.BufferPollInterval = TimeSpan.FromMilliseconds(1);
        try
        {
            var result = await Service(fake).CaptureAsync(new CaptureRequest
            {
                OutputDirectory = _folder, BulbDuration = TimeSpan.FromMilliseconds(20), FileFormat = CaptureFileFormat.Jpeg
            });

            if (frameBit is null)
            {
                Assert.False(result.Success);
                Assert.Contains(PentaxPslrCameraService.BulbCloseFailedMessage, result.ErrorMessage);
                // The added sentence must not turn the failure into a lost link.
                Assert.NotEqual(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(result.ErrorMessage));
            }
            else
            {
                Assert.True(result.Success, result.ErrorMessage);
                Assert.Contains(PentaxPslrCameraService.BulbCloseUnconfirmedWarning, result.AfterSaveWarning);
            }
        }
        finally
        {
            PentaxPslrCameraService.BufferPollInterval = previous;
        }
    }

    [Fact]
    public void KeepAwakeAsksWindowsOnlyOnAChange()
    {
        var calls = new List<bool>();
        var keepAwake = new KeepAwake(calls.Add);

        keepAwake.Set(false);
        keepAwake.Set(true);
        keepAwake.Set(true);
        keepAwake.Set(false);

        Assert.Equal([true, false], calls);
    }

    private sealed class FixedOptions : ICameraConnectionOptionsProvider
    {
        public CameraConnectionOptions GetCurrent() => new() { TimeoutSeconds = 15, OutputDirectory = Path.GetTempPath() };
    }
}
