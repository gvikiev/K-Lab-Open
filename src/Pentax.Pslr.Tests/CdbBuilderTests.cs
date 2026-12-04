using Pentax.Pslr.Protocol;

namespace Pentax.Pslr.Tests;

public class CdbBuilderTests
{
    [Fact]
    public void SendArguments_BuildsExpectedCdb()
    {
        // offset=0x0004, size=0x0008 -> [F0 4F 04 00 08 00 00 00]
        byte[] cdb = CdbBuilder.SendArguments(0x0004, 0x0008);

        Assert.Equal([0xF0, 0x4F, 0x04, 0x00, 0x08, 0x00, 0x00, 0x00], cdb);
    }

    [Fact]
    public void SendCommand_BuildsExpectedCdb()
    {
        // group=0x18, number=0x15 (ISO), argsLength=0x0004 -> [F0 24 18 15 04 00 00 00]
        byte[] cdb = CdbBuilder.SendCommand(0x18, 0x15, 0x0004);

        Assert.Equal([0xF0, 0x24, 0x18, 0x15, 0x04, 0x00, 0x00, 0x00], cdb);
    }

    [Fact]
    public void SendCommand_DefaultsArgumentsLengthToZero()
    {
        byte[] cdb = CdbBuilder.SendCommand(0x10, 0x05);

        Assert.Equal([0xF0, 0x24, 0x10, 0x05, 0x00, 0x00, 0x00, 0x00], cdb);
    }

    [Fact]
    public void GetStatus_BuildsExpectedCdb()
    {
        byte[] cdb = CdbBuilder.GetStatus();

        Assert.Equal([0xF0, 0x26, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00], cdb);
    }

    [Fact]
    public void ReadResult_BuildsExpectedCdb()
    {
        // offset=0, length=0x0100 -> [F0 49 00 00 00 01 00 00]
        byte[] cdb = CdbBuilder.ReadResult(0x0000, 0x0100);

        Assert.Equal([0xF0, 0x49, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00], cdb);
    }
}
