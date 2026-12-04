using System.Buffers.Binary;
using Pentax.Pslr.Diagnostics;
using Pentax.Pslr.Models;
using Pentax.Pslr.Transport;

namespace Pentax.Pslr.Protocol;

/// <summary>
/// High-level command sequencing on top of <see cref="IPentaxTransport"/>: argument packing, the
/// 4F->24->26->49 sequence, and the two distinct status-polling patterns pkTriggerCord uses (pslr.c):
///
/// <list type="bullet">
/// <item><b>Fire-and-confirm</b> (connect/mode toggles, shutter, settings writes): send command, then poll
/// `get_status()` - which, faithfully ported from the original, loops <i>while</i> S1 stays 0x01 and returns
/// the final S1 byte as the outcome. No 0x49 read follows.</item>
/// <item><b>Fetch-result</b> (status reads, identity, buffer/segment/download): send command, then poll
/// `get_result()` until S0 signals ready, raise on an S1 error code, then `read_result()` via 0x49.</item>
/// </list>
///
/// This split looks asymmetric but is intentional - it mirrors what has run against real Pentax hardware in
/// pkTriggerCord for over a decade, which is exactly why a direct port is lower-risk than re-deriving the
/// polling rules from the protocol write-up alone.
/// </summary>
public sealed class PslrSession(IPentaxTransport transport, ICameraProfile profile, IPslrTracer? tracer = null)
{
    // Matches pslr.c's POLL_INTERVAL (50000us).
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>pslr.c's get_status() has no bound at all; this port gives up after this many polls (~25s at
    /// the 50ms cadence, plus the exchanges' own time) - see <see cref="WaitForCommandOutcomeAsync"/>.</summary>
    public const int DefaultOutcomePolls = 500;

    /// <summary>Extra <see cref="WaitForCommandOutcomeAsync"/> polls that cover <paramref name="expected"/> of
    /// legitimate camera-side busy time (e.g. an exposure in progress) on top of
    /// <see cref="DefaultOutcomePolls"/>. Counted at the nominal 50ms cadence, so the real wait is always at
    /// least <paramref name="expected"/> (each poll also costs an exchange, which only lengthens it).</summary>
    public static int OutcomePollsFor(TimeSpan expected) =>
        expected <= TimeSpan.Zero
            ? DefaultOutcomePolls
            : checked(DefaultOutcomePolls + (int)Math.Ceiling(expected.TotalMilliseconds / DefaultPollInterval.TotalMilliseconds));

    private readonly IPslrTracer _tracer = tracer ?? NullPslrTracer.Instance;

    /// <summary>Human-readable names for the [group number] pairs this app actually sends, purely to make a
    /// trace self-documenting without cross-referencing pentax_scsi_protocol.md - unrecognized pairs just
    /// show as hex. Not an exhaustive protocol map.</summary>
    private static readonly Dictionary<(byte Group, byte Number), string> CommandNames = new()
    {
        [(0x00, 0x00)] = "Set Connect Mode",
        [(0x00, 0x01)] = "Get Status",
        [(0x00, 0x04)] = "Get Identity",
        [(0x00, 0x08)] = "Get Full Status",
        [(0x00, 0x09)] = "DSPTaskWUReq",
        [(0x01, 0x01)] = "Get Firmware Version",
        [(0x02, 0x00)] = "Get Buffer Status",
        [(0x02, 0x01)] = "Select Buffer",
        [(0x02, 0x03)] = "Delete Buffer",
        [(0x04, 0x00)] = "Get Buffer Segment Info",
        [(0x04, 0x01)] = "Next Buffer Segment",
        [(0x06, 0x00)] = "Prepare Download",
        [(0x10, 0x05)] = "Shutter",
        [(0x10, 0x06)] = "AE Lock",
        [(0x10, 0x07)] = "Green Button",
        [(0x10, 0x08)] = "AE Unlock",
        [(0x10, 0x0A)] = "Connect",
        [(0x10, 0x0D)] = "Bulb",
        [(0x10, 0x11)] = "Dust Removal",
        [(0x18, 0x01)] = "Set Exposure Mode",
        [(0x18, 0x03)] = "Set AE Metering Mode",
        [(0x18, 0x04)] = "Set Flash Mode",
        [(0x18, 0x05)] = "Set AF Mode",
        [(0x18, 0x06)] = "Set AF Point Select",
        [(0x18, 0x07)] = "Set AF Point",
        [(0x18, 0x10)] = "Set White Balance Mode",
        [(0x18, 0x11)] = "Set White Balance Adjustment",
        [(0x18, 0x12)] = "Set Image Format",
        [(0x18, 0x15)] = "Set ISO",
        [(0x18, 0x16)] = "Set Shutter Speed",
        [(0x18, 0x17)] = "Set Aperture",
        [(0x18, 0x18)] = "Set Exposure Compensation",
        [(0x18, 0x1A)] = "Set Flash Exposure Compensation",
        [(0x18, 0x1B)] = "Set JPEG Image Tone",
        [(0x18, 0x1C)] = "Set Drive Mode",
        [(0x18, 0x1F)] = "Set RAW Format",
        [(0x18, 0x23)] = "Set Color Space",
        [(0x20, 0x06)] = "Read DateTime"
    };

    private static string Describe(byte group, byte number) =>
        CommandNames.TryGetValue((group, number), out var name) ? $"[{group:X2} {number:X2}] ({name})" : $"[{group:X2} {number:X2}]";

    /// <summary>Packs and sends arguments via `0x4F`. K200D (and every other currently supported profile)
    /// uses <see cref="ArgumentChunking.AllAtOnce"/>: all arguments go in one call starting at offset 0.</summary>
    public async Task SendArgumentsAsync(IReadOnlyList<uint> arguments, CancellationToken cancellationToken)
    {
        if (arguments.Count == 0)
        {
            return;
        }

        if (arguments.Count > 8)
        {
            // ArgumentOutOfRangeException (an ArgumentException subtype, so existing catch sites still match) -
            // DeepSeek audit 15 Nov 2026 P3-8.
            throw new ArgumentOutOfRangeException(
                nameof(arguments), arguments.Count,
                $"Too many arguments ({arguments.Count}): the camera's argument buffer only holds 8 (32 bytes).");
        }

        if (profile.ArgumentChunking != ArgumentChunking.AllAtOnce)
        {
            throw new NotSupportedException(
                $"ArgumentChunking.{profile.ArgumentChunking} is not implemented yet (only AllAtOnce, used by K200D).");
        }

        var buffer = new byte[4 * arguments.Count];
        for (var i = 0; i < arguments.Count; i++)
        {
            var slice = buffer.AsSpan(4 * i, 4);
            if (profile.ByteOrder == PentaxByteOrder.BigEndian)
            {
                BinaryPrimitives.WriteUInt32BigEndian(slice, arguments[i]);
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(slice, arguments[i]);
            }
        }

        var cdb = CdbBuilder.SendArguments(offsetBytes: 0, sizeBytes: (ushort)buffer.Length);
        await transport.ScsiWriteAsync(cdb, buffer, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Invokes `[group number]` via `0x24`. No data is transferred - the SCSI command itself has no payload.</summary>
    public Task SendCommandAsync(byte group, byte number, ushort argumentsLengthBytes, CancellationToken cancellationToken)
    {
        var cdb = CdbBuilder.SendCommand(group, number, argumentsLengthBytes);
        return transport.ScsiWriteAsync(cdb, ReadOnlyMemory<byte>.Empty, cancellationToken);
    }

    /// <summary>One raw `0x26 GetStatus` poll.</summary>
    public async Task<StatusWord> ReadStatusOnceAsync(CancellationToken cancellationToken)
    {
        var cdb = CdbBuilder.GetStatus();
        var raw = await transport.ScsiReadAsync(cdb, 8, cancellationToken).ConfigureAwait(false);
        var status = StatusWord.Parse(raw);

        // Decoded alongside the transport layer's own raw hex dump of the same exchange - this line
        // spells out what S0/S1/ResultLength actually mean (ready/busy/error, and which) without the
        // reader needing to decode StatusWord's bit layout by hand from the hex. S1=0x00 ("done/ok" in the
        // fire-and-confirm polling loop) isn't one of the named PslrStatusCode values (Success is 0x01,
        // which in that same context actually means "still busy" - see audit P0-5's note on this confusing
        // overlap), so it gets its own label here instead of showing as "unknown".
        if (!_tracer.IsEnabled)
        {
            // Audit 15 Nov 2026 P-01: this runs every 50ms while polling - don't format a line nobody reads.
            return status;
        }

        var s1Label = status.S1 switch
        {
            0x00 => "done/ok",
            _ when status.Code is { } code => code.ToString(),
            _ => "unknown"
        };
        _tracer.Trace($"  StatusWord: ResultLength={status.ResultLength} S0=0x{status.S0:X2}({(status.ResultReady ? "ready" : "not ready")}) " +
                      $"S1=0x{status.S1:X2}({s1Label}{(status.IsError ? ", ERROR" : "")})");
        return status;
    }

    /// <summary>Direct port of pslr.c's <c>get_status()</c>: polls while S1 stays 0x01, then returns the
    /// final S1 byte. Used after fire-and-confirm commands that don't produce a 0x49-readable result.
    /// <paramref name="maxPolls"/> defaults to <see cref="DefaultOutcomePolls"/> (~25s of 50ms polls); a caller
    /// that knows the camera may legitimately stay busy longer (a long exposure - audit 15 Nov 2026 F-01) passes
    /// a larger bound. Only the give-up point moves: the poll cadence and the commands sent are unchanged.</summary>
    public async Task<byte> WaitForCommandOutcomeAsync(CancellationToken cancellationToken, int maxPolls = DefaultOutcomePolls)
    {
        for (var i = 0; i < maxPolls; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = await ReadStatusOnceAsync(cancellationToken).ConfigureAwait(false);
            if (status.S1 != 0x01)
            {
                return status.S1;
            }

            await Task.Delay(DefaultPollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new PentaxProtocolException("Timed out waiting for the camera to confirm the command (status stuck at 0x01).");
    }

    /// <summary>Direct port of pslr.c's <c>get_result()</c>: polls until S0 signals the result is ready,
    /// throws on an S1 error code, otherwise returns the result length to pass to <see cref="ReadResultAsync"/>.</summary>
    public async Task<uint> WaitForResultAsync(CancellationToken cancellationToken, int maxPolls = 2000)
    {
        for (var i = 0; i < maxPolls; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = await ReadStatusOnceAsync(cancellationToken).ConfigureAwait(false);
            if (status.ResultReady)
            {
                if (status.IsError)
                {
                    throw new PentaxProtocolException($"Camera rejected the command: {status.Code} (S1=0x{status.S1:X2}).")
                    {
                        Code = status.Code
                    };
                }

                return status.ResultLength;
            }

            await Task.Delay(DefaultPollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new PentaxProtocolException("Timed out waiting for a result from the camera.");
    }

    /// <summary>Direct port of pslr.c's <c>read_result()</c>: reads <paramref name="length"/> bytes via `0x49`.</summary>
    public Task<byte[]> ReadResultAsync(uint length, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, ushort.MaxValue);
        var cdb = CdbBuilder.ReadResult(offsetBytes: 0, lengthBytes: (ushort)length);
        return transport.ScsiReadAsync(cdb, (int)length, cancellationToken);
    }

    /// <summary>Full sequence for a command that returns data: optional args -> command -> poll for result -> read it.</summary>
    public async Task<byte[]> ExecuteWithResultAsync(byte group, byte number, IReadOnlyList<uint>? arguments, CancellationToken cancellationToken)
    {
        arguments ??= [];
        var label = Describe(group, number);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_tracer.IsEnabled)
        {
            _tracer.Trace($"{label} ExecuteWithResult args=[{string.Join(",", arguments)}]");
        }

        if (arguments.Count > 0)
        {
            await SendArgumentsAsync(arguments, cancellationToken).ConfigureAwait(false);
        }

        await SendCommandAsync(group, number, (ushort)(4 * arguments.Count), cancellationToken).ConfigureAwait(false);
        var length = await WaitForResultAsync(cancellationToken).ConfigureAwait(false);
        var result = length == 0 ? [] : await ReadResultAsync(length, cancellationToken).ConfigureAwait(false);
        if (_tracer.IsEnabled)
        {
            _tracer.Trace($"{label} -> {result.Length} bytes in {ElapsedMs(started)} ms: {Convert.ToHexString(result)}");
        }

        return result;
    }

    /// <summary>Full sequence for a fire-and-confirm command: optional args -> command -> poll for S1 outcome.
    /// By default throws when the camera rejects the command (S1 is 0x81/0x82/0x83) - pass
    /// <paramref name="throwOnError"/> = false for best-effort cleanup commands (disconnect, cmd9 unwrap)
    /// where the caller wants to keep going regardless of the outcome.</summary>
    public async Task<byte> ExecuteFireAndForgetAsync(
        byte group, byte number, IReadOnlyList<uint>? arguments, CancellationToken cancellationToken, bool throwOnError = true,
        int maxOutcomePolls = DefaultOutcomePolls)
    {
        arguments ??= [];
        var label = Describe(group, number);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_tracer.IsEnabled)
        {
            _tracer.Trace($"{label} ExecuteFireAndForget args=[{string.Join(",", arguments)}]");
        }

        if (arguments.Count > 0)
        {
            await SendArgumentsAsync(arguments, cancellationToken).ConfigureAwait(false);
        }

        await SendCommandAsync(group, number, (ushort)(4 * arguments.Count), cancellationToken).ConfigureAwait(false);
        var s1 = await WaitForCommandOutcomeAsync(cancellationToken, maxOutcomePolls).ConfigureAwait(false);
        if (_tracer.IsEnabled)
        {
            _tracer.Trace($"{label} -> S1=0x{s1:X2} in {ElapsedMs(started)} ms");
        }

        if (throwOnError && s1 is (byte)PslrStatusCode.CommandNotAvailable or (byte)PslrStatusCode.CommandRejected or (byte)PslrStatusCode.IllegalParameter)
        {
            throw new PentaxProtocolException($"Camera rejected command {label}: S1=0x{s1:X2}.")
            {
                Code = (PslrStatusCode)s1
            };
        }

        return s1;
    }

    private static long ElapsedMs(long startTimestamp) =>
        (long)System.Diagnostics.Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
}
