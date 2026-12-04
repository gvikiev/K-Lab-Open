namespace Pentax.Pslr.Protocol;

/// <summary>
/// Builds the 8-byte vendor-specific Pentax SCSI CDBs. Every multi-byte field *inside the CDB itself*
/// (offsets/lengths) is little-endian regardless of the camera's own data byte order - that's a property
/// of the camera's firmware/data, not the CDB framing. See pentax_scsi_protocol.md sections 2.1-2.4.
/// </summary>
public static class CdbBuilder
{
    private const byte VendorOpcode = 0xF0;

    /// <summary>[F0 4F X0 X1 Y0 Y1 00 00] - write <paramref name="sizeBytes"/> bytes of argument data at
    /// <paramref name="offsetBytes"/> in the camera's argument buffer. Both must be 4-byte aligned; the
    /// argument buffer is at most 32 bytes (8 arguments of 4 bytes each).</summary>
    public static byte[] SendArguments(ushort offsetBytes, ushort sizeBytes) =>
        [VendorOpcode, (byte)ScsiType.SendArguments, Lo(offsetBytes), Hi(offsetBytes), Lo(sizeBytes), Hi(sizeBytes), 0, 0];

    /// <summary>[F0 24 C0 C1 X0 X1 00 00] - invoke command number <paramref name="commandNumber"/> in group
    /// <paramref name="commandGroup"/>. <paramref name="argumentsLengthBytes"/> is the previously-sent
    /// argument length; newer firmware ignores it, so 0 is always safe to pass.</summary>
    public static byte[] SendCommand(byte commandGroup, byte commandNumber, ushort argumentsLengthBytes = 0) =>
        [VendorOpcode, (byte)ScsiType.SendCommand, commandGroup, commandNumber, Lo(argumentsLengthBytes), Hi(argumentsLengthBytes), 0, 0];

    /// <summary>[F0 26 00 00 00 00 00 00] - poll the status of the last sent command. Read via scsi_read();
    /// the camera replies with an 8-byte <see cref="StatusWord"/>.</summary>
    public static byte[] GetStatus() =>
        [VendorOpcode, (byte)ScsiType.GetStatus, 0, 0, 0, 0, 0, 0];

    /// <summary>[F0 49 X0 X1 L0 L1 00 00] - read <paramref name="lengthBytes"/> bytes of result data starting
    /// at <paramref name="offsetBytes"/> (normally 0 and the full length from the last <see cref="StatusWord"/>).</summary>
    public static byte[] ReadResult(ushort offsetBytes, ushort lengthBytes) =>
        [VendorOpcode, (byte)ScsiType.ReadResult, Lo(offsetBytes), Hi(offsetBytes), Lo(lengthBytes), Hi(lengthBytes), 0, 0];

    private static byte Lo(ushort value) => (byte)(value & 0xFF);
    private static byte Hi(ushort value) => (byte)(value >> 8);
}
