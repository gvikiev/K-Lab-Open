using Pentax.Pslr.Commands;
using Pentax.Pslr.Models;
using Pentax.Pslr.Transport;

namespace Pentax.Pslr.Tests;

/// <summary>
/// Review 20 Nov 2026: closing a connection on a dead link ran the best-effort disconnect twice - once from the camera
/// service's close (TryDisconnectAsync, 5 s) and again from DisposeAsync (3 s), because a failed attempt leaves the
/// camera marked as "in connect mode". The camera lock was held for both.
/// </summary>
public class DisconnectOnceTests
{
    private static readonly ICameraProfile Profile = new K200DProfile();

    [Fact]
    public async Task DisposeAfterAFailedTryDisconnect_DoesNotTryAgain()
    {
        var transport = new DyingTransport();
        var camera = new PentaxCamera(transport, Profile);
        // Steps 1-2 of the handshake succeed (Connect Mode entered), then the link dies.
        await Assert.ThrowsAsync<PentaxTransportException>(() => camera.ConnectAsync());

        await camera.TryDisconnectAsync();
        var writesAfterFirstAttempt = transport.Writes;

        await camera.DisposeAsync();

        Assert.True(writesAfterFirstAttempt > 0);
        Assert.Equal(writesAfterFirstAttempt, transport.Writes);
        Assert.True(transport.Disposed);
    }

    [Fact]
    public async Task DisposeWithoutAnEarlierAttempt_StillDisconnects()
    {
        var transport = new DyingTransport();
        var camera = new PentaxCamera(transport, Profile);
        await Assert.ThrowsAsync<PentaxTransportException>(() => camera.ConnectAsync());
        var writesBefore = transport.Writes;

        await camera.DisposeAsync();

        Assert.True(transport.Writes > writesBefore);
    }

    /// <summary>Answers the first handshake step (Get Status: result ready, empty) and the second (Set Connect Mode:
    /// done), then every read fails like an unplugged camera. Writes are counted even when they fail.</summary>
    private sealed class DyingTransport : IPentaxTransport
    {
        private readonly Queue<byte[]> _reads = new(
        [
            [0, 0, 0, 0, 0, 0, 0x01, 0x00], // Get Status: ready, length 0
            [0, 0, 0, 0, 0, 0, 0x00, 0x00]  // Set Connect Mode(1): done
        ]);

        public int Writes { get; private set; }

        public bool Disposed { get; private set; }

        public bool IsConnected { get; private set; }

        public Task ConnectAsync(CancellationToken cancellationToken)
        {
            IsConnected = true;
            return Task.CompletedTask;
        }

        public Task ScsiWriteAsync(ReadOnlyMemory<byte> cdb, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            Writes++;
            return _reads.Count == 0 && Writes > 3 ? throw new PentaxTransportException("camera gone") : Task.CompletedTask;
        }

        public Task<byte[]> ScsiReadAsync(ReadOnlyMemory<byte> cdb, int length, CancellationToken cancellationToken) =>
            _reads.Count > 0 ? Task.FromResult(_reads.Dequeue()) : throw new PentaxTransportException("camera gone");

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            IsConnected = false;
            return ValueTask.CompletedTask;
        }
    }
}
