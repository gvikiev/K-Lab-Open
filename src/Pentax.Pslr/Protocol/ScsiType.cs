namespace Pentax.Pslr.Protocol;

/// <summary>
/// The `TT` byte of a vendor-specific Pentax SCSI command (`[F0 TT ...]`).
/// See pentax_scsi_protocol.md section 2.
/// </summary>
public enum ScsiType : byte
{
    SendCommand = 0x24,
    GetStatus = 0x26,
    SendArguments = 0x4F,
    ReadResult = 0x49
}
