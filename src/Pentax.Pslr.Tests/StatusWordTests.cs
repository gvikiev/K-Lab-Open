using Pentax.Pslr.Protocol;

namespace Pentax.Pslr.Tests;

public class StatusWordTests
{
    [Fact]
    public void Parse_ReadsLengthStatusAndSuccess()
    {
        // length=0x00000258 (600), S0=0x01 (ready), S1=0x01 (success)
        byte[] raw = [0x58, 0x02, 0x00, 0x00, 0x00, 0x00, 0x01, 0x01];

        var status = StatusWord.Parse(raw);

        Assert.Equal(600u, status.ResultLength);
        Assert.True(status.ResultReady);
        Assert.True(status.Succeeded);
        Assert.False(status.IsError);
        Assert.Equal(PslrStatusCode.Success, status.Code);
    }

    [Theory]
    [InlineData(0x81, PslrStatusCode.CommandNotAvailable)]
    [InlineData(0x82, PslrStatusCode.CommandRejected)]
    [InlineData(0x83, PslrStatusCode.IllegalParameter)]
    public void Parse_RecognisesErrorCodes(byte s1, PslrStatusCode expected)
    {
        byte[] raw = [0, 0, 0, 0, 0, 0, 0x00, s1];

        var status = StatusWord.Parse(raw);

        Assert.True(status.IsError);
        Assert.False(status.Succeeded);
        Assert.Equal(expected, status.Code);
    }

    [Fact]
    public void Parse_NotReady_WhenS0IsZero()
    {
        byte[] raw = [0, 0, 0, 0, 0, 0, 0x00, 0x01];

        var status = StatusWord.Parse(raw);

        Assert.False(status.ResultReady);
    }

    [Fact]
    public void Parse_ThrowsOnShortInput()
    {
        Assert.Throws<ArgumentException>(() => StatusWord.Parse(new byte[4]));
    }
}
