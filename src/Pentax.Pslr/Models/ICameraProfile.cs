namespace Pentax.Pslr.Models;

/// <summary>
/// Per-camera-model knowledge: how to identify it, how it expects arguments and data to be packed, and
/// how to parse its full-status dump. Pentax's protocol is shared across models but byte order, argument
/// buffer size and status field offsets differ per model - see pentax_scsi_protocol.md and pslr_model.c.
/// </summary>
public interface ICameraProfile
{
    /// <summary>The 32-bit camera ID returned by `[00 04] Get Identity`.</summary>
    uint Id { get; }

    string Name { get; }

    PentaxByteOrder ByteOrder { get; }

    ArgumentChunking ArgumentChunking { get; }

    /// <summary>True only for very old (*ist-series) cameras; changes the connect handshake (pslr.c's
    /// pslr_connect: `old_scsi_command` cameras take an extra `[00 05] Connect` step instead of `[00 09]`).</summary>
    bool OldScsiCommand { get; }

    /// <summary>Expected size in bytes of the `[00 08] Get Full Status` dump for this model.</summary>
    int StatusBufferSize { get; }

    int IsoMin { get; }

    int IsoMax { get; }

    /// <summary>Denominator of the fastest shutter speed, e.g. 4000 for 1/4000s.</summary>
    int FastestShutterSpeedDenominator { get; }

    /// <summary>True for "most cameras" (pslr.c's own comment) including the K200D: `[18 01] Exposure Mode`
    /// expects the compact <c>pslr_gui_exposure_mode_t</c> numbering (P=1, Tv=3, Av=4, M=6, B=7, ...), not
    /// the full <c>pslr_exposure_mode_t</c> numbering used elsewhere (P=0, Tv=4, Av=5, M=8, B=9, ...). Easy
    /// to miss from the protocol write-up alone - this is exactly the kind of quirk a direct port catches.</summary>
    bool NeedsExposureModeConversion { get; }

    /// <summary>True for older cameras (K200D included - its old_bulb_mode flag in pslr_model.c) that use the
    /// simple bulb protocol (`[10 0D] Bulb` + shutter release, timed by the host) rather than the newer
    /// bulb_timer camera-side setting.</summary>
    bool OldBulbMode { get; }

    PslrStatus ParseStatus(ReadOnlySpan<byte> statusBuffer);
}
