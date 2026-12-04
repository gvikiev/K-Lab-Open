using PentaxK200D.Camera.Workflow;
using Xunit;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>Audit IMP-3: both scratch files of a disposable RAW+JPEG test shot are deleted; a kept one keeps both.</summary>
public sealed class TestShotScratchTests
{
    [Fact]
    public void ARawPlusJpegTestShotDeletesBothFiles() =>
        Assert.Equal([@"C:\t\test.pef", @"C:\t\test.jpg"], TestShotScratch.PathsToDelete(@"C:\t\test.pef", @"C:\t\test.jpg", keep: false));

    [Fact]
    public void AJpegTestShotDeletesOneFile() =>
        Assert.Equal([@"C:\t\test.jpg"], TestShotScratch.PathsToDelete(@"C:\t\test.jpg", null, keep: false));

    [Fact]
    public void AKeptTestShotDeletesNothing() =>
        Assert.Empty(TestShotScratch.PathsToDelete(@"C:\t\test.pef", @"C:\t\test.jpg", keep: true));
}
