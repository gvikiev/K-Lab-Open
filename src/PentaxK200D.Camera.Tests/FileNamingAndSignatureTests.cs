using PentaxK200D.Camera.Services;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests;

public class SanitizeFileNamePrefixTests
{
    [Fact]
    public void LeavesAnOrdinaryPrefixUnchanged()
    {
        Assert.Equal("k200d_20261114_120000", PentaxPslrCameraService.SanitizeFileNamePrefix("k200d_20261114_120000"));
    }

    [Theory]
    [InlineData("a/b\\c", "abc")]
    [InlineData("a:b*c?d", "abcd")]
    public void StripsCharactersWindowsRejectsInFileNames(string input, string expected)
    {
        Assert.Equal(expected, PentaxPslrCameraService.SanitizeFileNamePrefix(input));
    }

    [Fact]
    public void StripsDirectoryTraversalSequences()
    {
        // Audit P1-6: CaptureRequest.OutputFilePrefix is a public, freely-settable property of the
        // ICameraService contract, not just something this app's own code builds from a fixed string.
        var sanitized = PentaxPslrCameraService.SanitizeFileNamePrefix("../../etc/passwd");
        Assert.DoesNotContain("..", sanitized);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("///")]
    public void FallsBackToADefaultWhenNothingUsableSurvives(string input)
    {
        Assert.Equal("capture", PentaxPslrCameraService.SanitizeFileNamePrefix(input));
    }
}

/// <summary>Audit P0-3: a downloaded buffer must pass a signature check before the file is saved and the
/// camera-side buffer is deleted.</summary>
public class ImageSignatureTests
{
    [Fact]
    public void Jpeg_WithSoiAndEoi_IsValidWithNoWarning()
    {
        byte[] bytes = [0xFF, 0xD8, 0x01, 0x02, 0x03, 0xFF, 0xD9];
        Assert.True(ImageSignature.IsValid(CaptureFileFormat.Jpeg, bytes, out var warning));
        Assert.Null(warning);
    }

    [Fact]
    public void Jpeg_WithoutEoi_IsValidButWarns()
    {
        // Not a hard failure - trailing padding after EOI (or data truncated right at the tail) is plausible
        // and unconfirmed without a real camera, per the audit's own hedge on this check.
        byte[] bytes = [0xFF, 0xD8, 0x01, 0x02, 0x03];
        Assert.True(ImageSignature.IsValid(CaptureFileFormat.Jpeg, bytes, out var warning));
        Assert.NotNull(warning);
    }

    [Fact]
    public void Jpeg_WithoutSoi_IsInvalid()
    {
        byte[] bytes = [0x00, 0x00, 0x01, 0x02, 0xFF, 0xD9];
        Assert.False(ImageSignature.IsValid(CaptureFileFormat.Jpeg, bytes, out _));
    }

    [Theory]
    [InlineData(CaptureFileFormat.Pef)]
    [InlineData(CaptureFileFormat.Dng)]
    public void RawFormats_WithLittleEndianTiffHeader_AreValid(CaptureFileFormat format)
    {
        byte[] bytes = [0x49, 0x49, 0x2A, 0x00, 0x01, 0x02, 0x03, 0x04];
        Assert.True(ImageSignature.IsValid(format, bytes, out var warning));
        Assert.Null(warning);
    }

    [Theory]
    [InlineData(CaptureFileFormat.Pef)]
    [InlineData(CaptureFileFormat.Dng)]
    public void RawFormats_WithBigEndianTiffHeader_AreValid(CaptureFileFormat format)
    {
        byte[] bytes = [0x4D, 0x4D, 0x00, 0x2A, 0x01, 0x02, 0x03, 0x04];
        Assert.True(ImageSignature.IsValid(format, bytes, out _));
    }

    [Fact]
    public void RawFormat_WithoutTiffHeader_IsInvalid()
    {
        byte[] bytes = [0xFF, 0xD8, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
        Assert.False(ImageSignature.IsValid(CaptureFileFormat.Pef, bytes, out _));
    }

    [Fact]
    public void EmptyBuffer_IsAlwaysInvalid()
    {
        Assert.False(ImageSignature.IsValid(CaptureFileFormat.Jpeg, [], out _));
        Assert.False(ImageSignature.IsValid(CaptureFileFormat.Pef, [], out _));
    }
}
