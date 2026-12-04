namespace Pentax.Pslr.Models;

/// <summary>Buffer type values for `[02 01] Select Buffer`, from pentax_scsi_protocol.md section 3.2.</summary>
public enum PslrBufferType
{
    Pef = 0,
    Dng = 1,
    JpegMax = 2,
    JpegMaxM1 = 3,
    JpegMaxM2 = 4,
    JpegMaxM3 = 5,
    Preview = 8,
    Thumbnail = 9
}
