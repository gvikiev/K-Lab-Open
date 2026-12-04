using System.Buffers.Binary;

namespace Pentax.Pslr.Protocol;

/// <summary>Result code in the second byte (S1) of a <see cref="StatusWord"/>. pentax_scsi_protocol.md 2.3.</summary>
public enum PslrStatusCode : byte
{
    Success = 0x01,
    CommandNotAvailable = 0x81,
    CommandRejected = 0x82,
    IllegalParameter = 0x83
}

/// <summary>
/// The 8-byte reply to a `0x26 GetStatus` SCSI command: `[L0 L1 L2 L3 00 00 S0 S1]`.
/// `L0..L3` (little-endian, regardless of the camera's own byte order - this is CDB-level framing) is the
/// byte length of the pending result; `S0 == 0x01` means the result is ready to read; `S1` is the outcome.
/// </summary>
public readonly record struct StatusWord(uint ResultLength, byte S0, byte S1)
{
    public bool ResultReady => S0 == 0x01;

    public bool Succeeded => S1 == (byte)PslrStatusCode.Success;

    public bool IsError => S1 is (byte)PslrStatusCode.CommandNotAvailable
        or (byte)PslrStatusCode.CommandRejected
        or (byte)PslrStatusCode.IllegalParameter;

    public PslrStatusCode? Code => Enum.IsDefined((PslrStatusCode)S1) ? (PslrStatusCode)S1 : null; // generic overload: no boxing (audit 15 Nov 2026 P-09)

    public static StatusWord Parse(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 8)
        {
            throw new ArgumentException($"Status reply must be at least 8 bytes, got {raw.Length}.", nameof(raw));
        }

        return new StatusWord(BinaryPrimitives.ReadUInt32LittleEndian(raw), raw[6], raw[7]);
    }
}
