namespace Pentax.Pslr.Models;

/// <summary>
/// A camera's own internal data byte order (distinct from the little-endian CDB framing fields).
/// Per pentax_scsi_protocol.md: older Pentax cameras (including the K200D) are big-endian; K-3 and later
/// are little-endian. This is a property of the camera model, not a library-wide constant.
/// </summary>
public enum PentaxByteOrder
{
    BigEndian,
    LittleEndian
}

/// <summary>Whether a camera needs its SCSI arguments sent in one batch or one 4-byte argument per SCSI command.</summary>
public enum ArgumentChunking
{
    /// <summary>All arguments in a single `0x4F Send Arguments` call (newer cameras, incl. K200D).</summary>
    AllAtOnce,

    /// <summary>One argument per `0x4F` call, each at its own 4-byte-aligned offset (very old cameras with tiny argument buffers).</summary>
    OneAtATime
}
