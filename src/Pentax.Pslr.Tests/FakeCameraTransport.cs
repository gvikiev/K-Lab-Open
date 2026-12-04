using Pentax.Pslr.Transport;

namespace Pentax.Pslr.Tests;

/// <summary>
/// Scripted <see cref="IPentaxTransport"/> test double: records every CDB sent, and replays a pre-programmed
/// queue of responses for <see cref="ScsiReadAsync"/> calls. This is enough to drive <see cref="Pentax.Pslr.Protocol.PslrSession"/>
/// through specific sequences (success, busy-then-ready, error codes) without a full protocol state machine.
/// </summary>
public sealed class FakeCameraTransport : IPentaxTransport
{
    private readonly Queue<byte[]> _readResponses = new();

    public List<(byte[] Cdb, byte[] Data)> Writes { get; } = [];

    public List<byte[]> ReadCdbs { get; } = [];

    public bool IsConnected { get; private set; }

    public void EnqueueRead(byte[] response) => _readResponses.Enqueue(response);

    public Task ConnectAsync(CancellationToken cancellationToken)
    {
        IsConnected = true;
        return Task.CompletedTask;
    }

    public Task ScsiWriteAsync(ReadOnlyMemory<byte> cdb, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        Writes.Add((cdb.ToArray(), data.ToArray()));
        return Task.CompletedTask;
    }

    public Task<byte[]> ScsiReadAsync(ReadOnlyMemory<byte> cdb, int length, CancellationToken cancellationToken)
    {
        ReadCdbs.Add(cdb.ToArray());
        if (_readResponses.Count == 0)
        {
            throw new InvalidOperationException("FakeCameraTransport: no more scripted read responses.");
        }

        var response = _readResponses.Dequeue();
        if (response.Length != length)
        {
            throw new InvalidOperationException(
                $"FakeCameraTransport: scripted response is {response.Length} bytes, caller expected {length}.");
        }

        return Task.FromResult(response);
    }

    public ValueTask DisposeAsync()
    {
        IsConnected = false;
        return ValueTask.CompletedTask;
    }
}
