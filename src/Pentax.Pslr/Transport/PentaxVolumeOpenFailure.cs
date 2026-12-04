namespace Pentax.Pslr.Transport;

/// <summary>Why a volume that identified as a Pentax could not be opened read/write (FR v1.0 FR-CON-06, 21 Nov 2026).</summary>
internal enum PentaxVolumeOpenFailure
{
    None,

    /// <summary>Windows error 5: the process is not elevated (roadmap A3 / 4.2).</summary>
    AccessDenied,

    /// <summary>Windows error 32: another program holds the volume.</summary>
    InUse
}
