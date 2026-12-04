using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PentaxK200D.Core.Configuration;

namespace PentaxK200D.Camera.Broker;

/// <summary>
/// Audit F-07 / roadmap C2 (privilege broker): the wire format between the non-elevated app and the elevated camera
/// broker process. One duplex named pipe carries length-prefixed UTF-8 JSON frames (4-byte little-endian length, then
/// the JSON of one <see cref="BrokerMessage"/>). Requests and responses are matched by <see cref="BrokerMessage.Id"/>,
/// so several calls can be in flight (the camera service itself still serializes them on its own lock).
/// </summary>
public static class BrokerProtocol
{
    /// <summary>Bumped when the message shape changes; the app and the broker ship together, the check only catches a
    /// stale broker left over from another build.</summary>
    // 2: capture stages on log lines and CaptureResult.Timings (FR v1.0 FR-CAP-03, 21 Nov 2026)
    // 3: CameraStatus.ModeDial & co., per-setting outcomes on capture and apply results (capture-process redesign, stages A/D)
    // 4: CameraStatus.BatteryRestRaw/BatteryLoadRaw (battery stage 3a, 21 Nov 2026)
    // 5: CameraStatus.WhiteBalanceValue/AeMeteringValue/FlashModeValue/ColorSpaceValue (field-findings block 2)
    public const int Version = 5;

    /// <summary>Upper bound for one frame - status buffers and capture results are a few KB.</summary>
    public const int MaxFrameBytes = 4 * 1024 * 1024;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task WriteAsync(Stream stream, BrokerMessage message, SemaphoreSlim writeLock, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);
        if (json.Length > MaxFrameBytes)
        {
            throw new InvalidDataException($"Broker message too large ({json.Length} bytes).");
        }

        var frame = new byte[4 + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, json.Length);
        json.CopyTo(frame, 4);

        await writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            writeLock.Release();
        }
    }

    /// <summary>Reads one frame; null at the end of the stream (the other side closed the pipe).</summary>
    public static async Task<BrokerMessage?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[4];
        if (!await ReadExactlyOrEndAsync(stream, header, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > MaxFrameBytes)
        {
            throw new InvalidDataException($"Invalid broker frame length {length}.");
        }

        var body = new byte[length];
        if (!await ReadExactlyOrEndAsync(stream, body, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return JsonSerializer.Deserialize<BrokerMessage>(body, JsonOptions)
               ?? throw new InvalidDataException("Empty broker message.");
    }

    public static JsonElement ToPayload<T>(T value) => JsonSerializer.SerializeToElement(value, JsonOptions);

    public static T FromPayload<T>(JsonElement? payload) =>
        payload is { } element
            ? element.Deserialize<T>(JsonOptions) ?? throw new InvalidDataException($"Missing {typeof(T).Name} payload.")
            : throw new InvalidDataException($"Missing {typeof(T).Name} payload.");

    private static async Task<bool> ReadExactlyOrEndAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (n == 0)
            {
                return false;
            }

            read += n;
        }

        return true;
    }

    internal static string Describe(Exception ex) => ex.Message.Length > 0 ? ex.Message : ex.GetType().Name;

    internal static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
}

/// <summary>Message kinds on the broker pipe.</summary>
public static class BrokerMessageKind
{
    public const string Hello = "hello";
    public const string Request = "request";
    public const string Response = "response";
    public const string Cancel = "cancel";
    public const string Log = "log";
}

/// <summary>How a failed request failed, so the client can rethrow the same kind of exception the in-process service
/// would have thrown.</summary>
public static class BrokerErrorKind
{
    public const string Cancelled = "cancelled";
    public const string Transport = "transport";
    public const string Protocol = "protocol";
    public const string InvalidArgument = "argument";
    public const string Other = "other";
}

/// <summary>One frame on the broker pipe. Which members are set depends on <see cref="Kind"/>.</summary>
public sealed record BrokerMessage
{
    public required string Kind { get; init; }

    public long Id { get; init; }

    /// <summary>Request: the <c>ICameraService</c> member to call (see <see cref="BrokerMethods"/>).</summary>
    public string? Method { get; init; }

    /// <summary>Request: the call's argument; response: its result; log: the log entry; hello: the version.</summary>
    public JsonElement? Payload { get; init; }

    /// <summary>Request: the app's current connection options (timeout), applied before the call.</summary>
    public CameraConnectionOptions? Options { get; init; }

    public bool Ok { get; init; }

    public string? ErrorKind { get; init; }

    public string? Error { get; init; }
}

/// <summary>The <c>ICameraService</c> members the broker forwards - one constant per member.</summary>
public static class BrokerMethods
{
    public const string GetStatus = "GetStatus";
    public const string GetSettings = "GetSettings";
    public const string Capture = "Capture";
    public const string EndBulbExposureEarly = "EndBulbExposureEarly";
    public const string ApplySettings = "ApplySettings";
    public const string SetDriveMode = "SetDriveMode";
    public const string SetFlashMode = "SetFlashMode";
    public const string SetWhiteBalance = "SetWhiteBalance";
    public const string SetAutoFocusMode = "SetAutoFocusMode";
    public const string SetAeMetering = "SetAeMetering";
    public const string SetColorSpace = "SetColorSpace";
    public const string SetAfPointSelect = "SetAfPointSelect";
    public const string SetAfPoint = "SetAfPoint";
    public const string PressGreenButton = "PressGreenButton";
    public const string TriggerAutoFocus = "TriggerAutoFocus";
    public const string SetAeLock = "SetAeLock";
    public const string PressDustRemoval = "PressDustRemoval";
    public const string ImportPendingFrames = "ImportPendingFrames";
}
