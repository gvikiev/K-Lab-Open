using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Pentax.Pslr.Commands;
using Pentax.Pslr.Diagnostics;
using Pentax.Pslr.Models;
using Pentax.Pslr.Protocol;
using Pentax.Pslr.Transport;

namespace Pentax.Pslr.Tests;

/// <summary>
/// Regression tests for the 15 November 2026 audit remediation (audit/15November2026_Remediation.md): status
/// field aliasing (DeepSeek P0-1), the tracer's IsEnabled gate (P-01/P1-2), the extended outcome wait for long
/// exposures (F-01), PentaxCamera.IsConnected (P2-7), and the blittable P/Invoke layout (P-04/P1-3).
/// </summary>
public class AuditRemediationTests
{
    private static readonly ICameraProfile Profile = new K200DProfile();

    private static readonly byte[] Done = [0, 0, 0, 0, 0, 0, 0x00, 0x00];
    private static readonly byte[] Busy = [0, 0, 0, 0, 0, 0, 0x00, 0x01];

    private static byte[] StatusBufferWithDistinctBytes()
    {
        var buffer = new byte[408];
        for (var i = 0; i < buffer.Length; i++)
        {
            buffer[i] = (byte)(i * 7 + 3);
        }

        return buffer;
    }

    [Fact]
    public void K200DParseStatus_CurrentAndSetAperture_ReadTheSameBytes_AsPkTriggerCordDoes()
    {
        var buffer = StatusBufferWithDistinctBytes();

        var status = Profile.ParseStatus(buffer);

        // pkTriggerCord's ipslr_status_parse_k200d reads both from buf[0x34]/buf[0x38] (P0-1 is not a bug).
        Assert.Equal(status.SetAperture, status.CurrentAperture);
        Assert.Equal(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(0x34, 4)), status.SetAperture.Nominator);
        Assert.Equal(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(0x38, 4)), status.SetAperture.Denominator);
    }

    [Fact]
    public void K200DParseStatus_CurrentAndFixedIso_ReadTheSameBytes_AsPkTriggerCordDoes()
    {
        var buffer = StatusBufferWithDistinctBytes();

        var status = Profile.ParseStatus(buffer);

        Assert.Equal(status.FixedIso, status.CurrentIso);
        Assert.Equal(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(0x60, 4)), status.FixedIso);
    }

    [Fact]
    public void K200DParseStatus_ShutterSpeeds_StillComeFromDistinctOffsets()
    {
        // The aliasing above is specific to aperture/ISO: set (0x2c) and current (0x104) shutter speed differ.
        var status = Profile.ParseStatus(StatusBufferWithDistinctBytes());

        Assert.NotEqual(status.SetShutterSpeed, status.CurrentShutterSpeed);
    }

    [Fact]
    public void NullTracer_IsDisabled_AndADefaultTracer_IsEnabled()
    {
        Assert.False(NullPslrTracer.Instance.IsEnabled);
        IPslrTracer defaultTracer = new DefaultTracer();
        Assert.True(defaultTracer.IsEnabled);
    }

    [Fact]
    public async Task DisabledTracer_ReceivesNothing_ButTheCommandStillRuns()
    {
        var transport = new FakeCameraTransport();
        transport.EnqueueRead(Done);
        var tracer = new RecordingTracer(enabled: false);
        var session = new PslrSession(transport, Profile, tracer);

        var s1 = await session.ExecuteFireAndForgetAsync(0x10, 0x05, [2], CancellationToken.None);

        Assert.Equal(0x00, s1);
        Assert.Empty(tracer.Lines);
        Assert.Equal(2, transport.Writes.Count); // arguments + command, unchanged by tracing
    }

    [Fact]
    public async Task EnabledTracer_StillReceivesProtocolLines()
    {
        var transport = new FakeCameraTransport();
        transport.EnqueueRead(Done);
        var tracer = new RecordingTracer(enabled: true);
        var session = new PslrSession(transport, Profile, tracer);

        await session.ExecuteFireAndForgetAsync(0x10, 0x05, [2], CancellationToken.None);

        Assert.Contains(tracer.Lines, l => l.Contains("ExecuteFireAndForget", StringComparison.Ordinal));
        Assert.Contains(tracer.Lines, l => l.Contains("StatusWord", StringComparison.Ordinal));
    }

    [Fact]
    public void OutcomePollsFor_AddsTheExpectedBusyTime_AtTheNominalCadence()
    {
        Assert.Equal(PslrSession.DefaultOutcomePolls, PslrSession.OutcomePollsFor(TimeSpan.Zero));
        Assert.Equal(PslrSession.DefaultOutcomePolls, PslrSession.OutcomePollsFor(TimeSpan.FromSeconds(-1)));
        // 30s at 50ms/poll = 600 extra polls.
        Assert.Equal(PslrSession.DefaultOutcomePolls + 600, PslrSession.OutcomePollsFor(TimeSpan.FromSeconds(30)));
        Assert.Equal(PslrSession.DefaultOutcomePolls + 1, PslrSession.OutcomePollsFor(TimeSpan.FromMilliseconds(1)));
    }

    [Fact]
    public async Task ExecuteFireAndForget_GivesUp_AtTheRequestedOutcomeBound()
    {
        var transport = new FakeCameraTransport();
        transport.EnqueueRead(Busy);
        transport.EnqueueRead(Busy);
        var session = new PslrSession(transport, Profile);

        await Assert.ThrowsAsync<PentaxProtocolException>(() =>
            session.ExecuteFireAndForgetAsync(0x10, 0x05, [2], CancellationToken.None, maxOutcomePolls: 2));
    }

    [Fact]
    public async Task ExecuteFireAndForget_KeepsPolling_WhileWithinALargerOutcomeBound()
    {
        var transport = new FakeCameraTransport();
        transport.EnqueueRead(Busy);
        transport.EnqueueRead(Busy);
        transport.EnqueueRead(Done);
        var session = new PslrSession(transport, Profile);

        var s1 = await session.ExecuteFireAndForgetAsync(0x10, 0x05, [2], CancellationToken.None, maxOutcomePolls: 3);

        Assert.Equal(0x00, s1);
        Assert.Equal(3, transport.ReadCdbs.Count);
    }

    [Fact]
    public async Task PressShutterWithExposure_SendsExactlyTheSameCommandAsThePlainPress()
    {
        var plain = new FakeCameraTransport();
        plain.EnqueueRead(Done);
        await new PentaxCamera(plain, Profile).PressShutterAsync(fullPress: true);

        var extended = new FakeCameraTransport();
        extended.EnqueueRead(Done);
        await new PentaxCamera(extended, Profile).PressShutterAsync(fullPress: true, TimeSpan.FromSeconds(30), CancellationToken.None);

        Assert.Equal(plain.Writes.Count, extended.Writes.Count);
        for (var i = 0; i < plain.Writes.Count; i++)
        {
            Assert.Equal(plain.Writes[i].Cdb, extended.Writes[i].Cdb);
            Assert.Equal(plain.Writes[i].Data, extended.Writes[i].Data);
        }
    }

    [Fact]
    public async Task PentaxCamera_IsConnected_FollowsADisposedTransport()
    {
        var transport = new FakeCameraTransport();
        var camera = new PentaxCamera(transport, Profile);
        await transport.ConnectAsync(CancellationToken.None);

        Assert.False(camera.IsConnected); // never handshaken

        await transport.DisposeAsync();
        Assert.False(camera.IsConnected);
    }

    [Fact]
    public void ScsiPassThroughStructs_AreBlittable_WithTheDdkLayout()
    {
        // Blittable: DeviceIoControl(ref ...) pins in place instead of marshalling copies (P-04).
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<NativeMethods.ScsiPassThroughWithBuffer>());

        // sizeof(SCSI_PASS_THROUGH_DIRECT) is 56 on x64 / 44 on x86; the _WITH_BUFFER wrapper adds a ULONG filler
        // and a 32-byte sense buffer. These are the values the former ByValArray layout produced too.
        var is64 = Environment.Is64BitProcess;
        Assert.Equal(is64 ? 56 : 44, Marshal.SizeOf<NativeMethods.ScsiPassThroughDirect>());
        Assert.Equal(is64 ? 96 : 80, Marshal.SizeOf<NativeMethods.ScsiPassThroughWithBuffer>());
        Assert.Equal(is64 ? 60 : 48, (int)NativeMethods.SenseBufOffset);
        Assert.Equal(is64 ? 36 : 28, (int)Marshal.OffsetOf<NativeMethods.ScsiPassThroughDirect>(nameof(NativeMethods.ScsiPassThroughDirect.Cdb)));
        Assert.Equal(Unsafe.SizeOf<NativeMethods.ScsiPassThroughWithBuffer>(), Marshal.SizeOf<NativeMethods.ScsiPassThroughWithBuffer>());
        Assert.Equal((uint)Marshal.SizeOf<NativeMethods.ScsiPassThroughWithBuffer>(), NativeMethods.ScsiPassThroughWithBufferSize);
    }

    /// <summary>Doesn't override IsEnabled - exercises the interface's default implementation.</summary>
    private sealed class DefaultTracer : IPslrTracer
    {
        public void Trace(string message)
        {
        }
    }

    private sealed class RecordingTracer(bool enabled) : IPslrTracer
    {
        public List<string> Lines { get; } = [];

        bool IPslrTracer.IsEnabled => enabled;

        public void Trace(string message) => Lines.Add(message);
    }
}
