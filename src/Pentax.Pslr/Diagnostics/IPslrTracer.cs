namespace Pentax.Pslr.Diagnostics;

/// <summary>
/// Optional protocol-level tracing hook (audit P1-11): every CDB sent, every SCSI status/sense word, and
/// every poll of the camera's status register can be reported here. Deliberately a tiny, dependency-free
/// interface rather than a hard reference to Microsoft.Extensions.Logging - this library is meant to stay
/// usable standalone (it's the LGPL-isolated piece - see the audit's "what's done well" list), so logging
/// is opt-in, not a mandatory dependency.
///
/// All members have a default no-op implementation, so passing a tracer is purely additive - nothing in the
/// protocol layer's behavior depends on whether one is attached. <see cref="NullPslrTracer"/> is the default
/// when no tracer is supplied.
/// </summary>
public interface IPslrTracer
{
    /// <summary>False when <see cref="Trace"/> would discard the message anyway (audit 15 Nov 2026 P-01 /
    /// DeepSeek P1-2). Hot paths - every SCSI exchange and every 50ms status poll - check this before
    /// building the message, so hex dumps and interpolated strings are never formatted just to be dropped.
    /// Defaults to true, so an existing tracer that doesn't override it keeps receiving everything.</summary>
    bool IsEnabled => true;

    /// <summary>One line of free-form trace detail - a CDB about to be sent, a parsed StatusWord, a sense
    /// buffer dump, a high-level step boundary ("ConnectAsync: step 4/7 - Get Identity"). Callers are
    /// expected to call this rarely enough per real-time poll that a slow tracer (e.g. writing to disk) does
    /// not materially perturb the 50ms poll cadence the protocol depends on - keep implementations fast
    /// (buffer, don't block on I/O per call) if timing-sensitive sequences are being traced.</summary>
    void Trace(string message);
}

/// <summary>Default, no-op <see cref="IPslrTracer"/> - used whenever a caller doesn't supply one.</summary>
public sealed class NullPslrTracer : IPslrTracer
{
    public static readonly NullPslrTracer Instance = new();

    private NullPslrTracer()
    {
    }

    public bool IsEnabled => false;

    public void Trace(string message)
    {
    }
}
