using PentaxK200D.Camera.Workflow;

namespace PentaxK200D.Camera.Tests.Workflow;

public class CameraFieldValuesTests
{
    [Theory]
    [InlineData("1/125", "1/125")]
    [InlineData("5/10", "0.5")]
    [InlineData("3/10", "0.3")]
    [InlineData("30", "30")]
    [InlineData("1/1", "1")]
    [InlineData("15/10", "1.5")]
    [InlineData("?", null)]
    [InlineData("0/10", null)]
    [InlineData(null, null)]
    public void AReportedShutterSpeedIsWrittenAsTheFieldAcceptsIt(string? reported, string? field) =>
        Assert.Equal(field, CameraFieldValues.Shutter(reported));

    [Fact]
    public void TheSameValueWrittenAnotherWayIsNotAChange()
    {
        Assert.True(CameraFieldValues.SameShutter("0.5", "1/2"));
        Assert.True(CameraFieldValues.SameShutter("5/10", "0.5"));
        Assert.False(CameraFieldValues.SameShutter("1/125", "1/90"));
        Assert.False(CameraFieldValues.SameShutter("", "1/90"));
        Assert.True(CameraFieldValues.SameNumber("8", "8.0"));
        Assert.True(CameraFieldValues.SameNumber("+0.0", "0"));
        Assert.False(CameraFieldValues.SameNumber("2.8", "4"));
        Assert.False(CameraFieldValues.SameNumber("abc", "4"));
    }

    [Fact]
    public void ApertureIsoAndEvAreWrittenFromTheStatus()
    {
        Assert.Equal("2.8", CameraFieldValues.Aperture("2.8"));
        Assert.Equal("8", CameraFieldValues.Aperture("8"));
        Assert.Null(CameraFieldValues.Aperture("0"));
        Assert.Equal("400", CameraFieldValues.Iso(400));
        Assert.Null(CameraFieldValues.Iso(0));
        Assert.Equal("+0.5", CameraFieldValues.ExposureCompensation(0.5));
        Assert.Equal("0.0", CameraFieldValues.ExposureCompensation(0));
        Assert.Null(CameraFieldValues.ExposureCompensation(null));
    }
}
