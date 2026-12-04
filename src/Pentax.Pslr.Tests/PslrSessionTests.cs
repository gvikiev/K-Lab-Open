using Pentax.Pslr.Models;
using Pentax.Pslr.Protocol;

namespace Pentax.Pslr.Tests;

public class PslrSessionTests
{
    private static readonly ICameraProfile Profile = new K200DProfile();

    [Fact]
    public async Task SendArgumentsAsync_PacksBigEndian_ForK200D()
    {
        var transport = new FakeCameraTransport();
        var session = new PslrSession(transport, Profile);

        await session.SendArgumentsAsync([1, 0x12345678], CancellationToken.None);

        Assert.Single(transport.Writes);
        var (cdb, data) = transport.Writes[0];
        Assert.Equal([0xF0, 0x4F, 0x00, 0x00, 0x08, 0x00, 0x00, 0x00], cdb); // offset=0, size=8
        Assert.Equal([0x00, 0x00, 0x00, 0x01, 0x12, 0x34, 0x56, 0x78], data); // big-endian, all at once
    }

    [Fact]
    public async Task SendArgumentsAsync_NoOp_WhenEmpty()
    {
        var transport = new FakeCameraTransport();
        var session = new PslrSession(transport, Profile);

        await session.SendArgumentsAsync([], CancellationToken.None);

        Assert.Empty(transport.Writes);
    }

    [Fact]
    public async Task WaitForCommandOutcomeAsync_LoopsWhileS1IsOne_ThenReturnsFinalByte()
    {
        var transport = new FakeCameraTransport();
        // S1 == 0x01 twice (still "stale"/busy per the ported get_status() semantics), then 0x00 (done).
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0x00, 0x01]);
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0x00, 0x01]);
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0x00, 0x00]);
        var session = new PslrSession(transport, Profile);

        var result = await session.WaitForCommandOutcomeAsync(CancellationToken.None);

        Assert.Equal(0x00, result);
        Assert.Equal(3, transport.ReadCdbs.Count);
    }

    [Fact]
    public async Task WaitForResultAsync_PollsUntilReady_ThenReturnsLength()
    {
        var transport = new FakeCameraTransport();
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0x00, 0x00]); // not ready yet (S0=0)
        transport.EnqueueRead([0x08, 0x00, 0x00, 0x00, 0, 0, 0x01, 0x01]); // ready, length=8, success
        var session = new PslrSession(transport, Profile);

        var length = await session.WaitForResultAsync(CancellationToken.None);

        Assert.Equal(8u, length);
    }

    [Fact]
    public async Task WaitForResultAsync_Throws_OnErrorStatus()
    {
        var transport = new FakeCameraTransport();
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0x01, 0x82]); // ready, CommandRejected
        var session = new PslrSession(transport, Profile);

        var ex = await Assert.ThrowsAsync<PentaxProtocolException>(() => session.WaitForResultAsync(CancellationToken.None));
        Assert.Equal(PslrStatusCode.CommandRejected, ex.Code);
    }

    [Fact]
    public async Task ExecuteWithResultAsync_SendsArgsCommandThenReadsResult()
    {
        var transport = new FakeCameraTransport();
        transport.EnqueueRead([0x04, 0x00, 0x00, 0x00, 0, 0, 0x01, 0x01]); // get_result: ready, length=4
        transport.EnqueueRead([0xDE, 0xAD, 0xBE, 0xEF]); // read_result payload
        var session = new PslrSession(transport, Profile);

        var result = await session.ExecuteWithResultAsync(0x00, 0x04, [1], CancellationToken.None);

        Assert.Equal([0xDE, 0xAD, 0xBE, 0xEF], result);
        Assert.Equal(2, transport.Writes.Count); // 0x4F SendArguments, then 0x24 SendCommand
        Assert.Equal(0x4F, transport.Writes[0].Cdb[1]);
        Assert.Equal(0x24, transport.Writes[1].Cdb[1]);
        Assert.Equal(0x00, transport.Writes[1].Cdb[2]); // group
        Assert.Equal(0x04, transport.Writes[1].Cdb[3]); // number
    }

    [Fact]
    public async Task ExecuteFireAndForgetAsync_SendsCommandThenPollsOutcome()
    {
        var transport = new FakeCameraTransport();
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0x00, 0x00]); // done, success-ish (S1 != 0x01)
        var session = new PslrSession(transport, Profile);

        var outcome = await session.ExecuteFireAndForgetAsync(0x10, 0x0A, [1], CancellationToken.None);

        Assert.Equal(0x00, outcome);
        Assert.Equal(2, transport.Writes.Count);
    }

    [Theory]
    [InlineData(0x81)]
    [InlineData(0x82)]
    [InlineData(0x83)]
    public async Task ExecuteFireAndForgetAsync_ThrowsByDefault_WhenCameraRejectsCommand(byte s1)
    {
        // Audit P0-5: the camera's own rejection codes used to be silently discarded everywhere - a setting
        // write, a shutter press, a buffer select could all "fail" on the wire and the caller would never know.
        var transport = new FakeCameraTransport();
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0x00, s1]);
        var session = new PslrSession(transport, Profile);

        var ex = await Assert.ThrowsAsync<PentaxProtocolException>(
            () => session.ExecuteFireAndForgetAsync(0x18, 0x15, [400], CancellationToken.None));
        Assert.Equal((PslrStatusCode)s1, ex.Code);
    }

    [Fact]
    public async Task ExecuteFireAndForgetAsync_DoesNotThrow_WhenThrowOnErrorIsFalse()
    {
        // Best-effort cleanup paths (disconnect, the [00 09](2) DSP wake-close) opt out of the default throw
        // so a rejected cleanup command never masks/replaces the real exception already in flight.
        var transport = new FakeCameraTransport();
        transport.EnqueueRead([0, 0, 0, 0, 0, 0, 0x00, 0x82]);
        var session = new PslrSession(transport, Profile);

        var outcome = await session.ExecuteFireAndForgetAsync(0x00, 0x00, [0], CancellationToken.None, throwOnError: false);

        Assert.Equal(0x82, outcome);
    }
}
