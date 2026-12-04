namespace Pentax.Pslr.Transport;

/// <summary>Thrown for any transport-level failure: camera not found, SCSI pass-through rejected, timeout, etc.</summary>
public sealed class PentaxTransportException : Exception
{
    public PentaxTransportException(string message) : base(message) { }

    public PentaxTransportException(string message, Exception innerException) : base(message, innerException) { }
}
