namespace Pentax.Pslr.Transport;

/// <summary>
/// Raw SCSI pass-through primitives for one Pentax camera connection. Mirrors pkTriggerCord's
/// scsi_write()/scsi_read() (pslr_scsi_win.c) exactly: a write sends an 8-byte CDB plus an optional
/// outgoing data buffer with no reply payload; a read sends a CDB and reads back exactly the requested
/// number of bytes. <see cref="Protocol.PslrSession"/> builds the 4F/24/26/49 command sequence on top of
/// these two operations - this interface has no protocol knowledge of its own.
/// </summary>
/// <remarks>Implementations are not required to be thread-safe (callers serialize every exchange), but
/// <see cref="IAsyncDisposable.DisposeAsync"/> must be idempotent - <c>PentaxCamera.DisposeAsync</c> may run
/// after an earlier dispose (DeepSeek audit 15 Nov 2026 P3-10).</remarks>
public interface IPentaxTransport : IAsyncDisposable
{
    bool IsConnected { get; }

    /// <summary>Finds and opens the camera. Throws if no Pentax camera is found in Mass Storage mode.</summary>
    Task ConnectAsync(CancellationToken cancellationToken);

    /// <summary>Sends an 8-byte CDB together with an outgoing data buffer (may be empty). No data is read back.</summary>
    Task ScsiWriteAsync(ReadOnlyMemory<byte> cdb, ReadOnlyMemory<byte> data, CancellationToken cancellationToken);

    /// <summary>Sends an 8-byte CDB and reads back exactly <paramref name="length"/> bytes.</summary>
    Task<byte[]> ScsiReadAsync(ReadOnlyMemory<byte> cdb, int length, CancellationToken cancellationToken);
}
