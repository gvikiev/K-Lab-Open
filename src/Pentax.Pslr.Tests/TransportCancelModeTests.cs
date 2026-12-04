using Pentax.Pslr.Transport;

namespace Pentax.Pslr.Tests;

/// <summary>
/// Release audit 27.11.2026 C1: aborting a SCSI exchange mid-transfer (CancelSynchronousIo) is hardware-unverified on the K200D,
/// so it is off by default - a cancellation then takes effect between commands, as before audit F-10. It stays available, opt-in,
/// for the field run.
/// </summary>
public class TransportCancelModeTests
{
    [Fact]
    public async Task ByDefaultACancelWaitsForTheRunningExchange()
    {
        await using var transport = new WindowsScsiTransport();

        Assert.False(transport.AbortsExchangeOnCancel);
    }

    [Fact]
    public async Task TheMidTransferAbortIsOptIn()
    {
        await using var transport = new WindowsScsiTransport(abortExchangeOnCancel: true);

        Assert.True(transport.AbortsExchangeOnCancel);
    }
}
