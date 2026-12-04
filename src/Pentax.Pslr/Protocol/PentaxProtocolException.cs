namespace Pentax.Pslr.Protocol;

/// <summary>Thrown when the camera rejects a command (0x81/0x82/0x83) or a protocol sequence times out or
/// returns an unexpected length.</summary>
public sealed class PentaxProtocolException : Exception
{
    public PentaxProtocolException(string message) : base(message) { }

    public PslrStatusCode? Code { get; init; }
}
