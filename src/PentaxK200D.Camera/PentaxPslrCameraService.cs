using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using Pentax.Pslr.Commands;
using Pentax.Pslr.Diagnostics;
using Pentax.Pslr.Models;
using Pentax.Pslr.Protocol;
using Pentax.Pslr.Transport;
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Configuration;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Services;

/// <summary>
/// The only <see cref="ICameraService"/> implementation: talks to the camera directly over SCSI pass-through
/// via the native <c>Pentax.Pslr</c> protocol port (no external binary). The first call opens a connection;
/// it's kept alive for <see cref="IdleDisconnectDelay"/> after each successful call and reused by whatever
/// comes next within that window, instead of reconnecting from scratch every time - see
/// <see cref="WithCameraAsync{T}"/>/<see cref="GetOrOpenConnectionAsync"/>.
///
/// Requires administrator rights (SCSI Pass-Through) - see PentaxCamera/WindowsScsiTransport.
/// </summary>
public sealed partial class PentaxPslrCameraService : ICameraService, IDisposable
{

    private readonly ICameraConnectionOptionsProvider _optionsProvider;

    private readonly ICameraProfile _profile = new K200DProfile();

    // Every public operation on this service opens its own connection, does its work, and disconnects - see
    // WithCameraAsync. Nothing here makes that safe to run concurrently (the protocol is a strict request/
    // response sequence, and two overlapping sessions on the same USB device will interleave their SCSI
    // commands), so every entry point serializes on this before touching the camera (audit P0-6).
    private readonly SemaphoreSlim _cameraLock = new(1, 1);

    // Every CDB/status/sense word and high-level protocol step is traced to a per-run file under
    // %AppData%\PentaxK200D\logs\ (audit P1-11) - the same mechanism PentaxK200D.Diagnostics uses, so a
    // trace captured from the app itself is directly comparable to one from the diagnostics tool.
    private readonly IPslrTracer _tracer;

    // Test seams (audit 15 Nov 2026 remediation): production always uses WindowsScsiTransport and the 45 s base
    // budget - see the public constructor.
    private readonly Func<IPentaxTransport> _transportFactory;

    private readonly TimeSpan? _baseBudgetOverride;

    // The firmware version never changes while the camera is running, so there is no reason to re-read it
    // ([01 01], another SCSI round-trip) on every single status refresh - audit P1-3's "cache the firmware
    // version" item.
    private string? _cachedFirmwareVersion;

    // Roadmap 1.2 ("instant preview"): a full connect handshake is ~9 SCSI round-trips - paid on *every*
    // call under the old one-shot-per-operation design, so clicking Capture then Refresh then Apply Settings
    // within a few seconds used to reconnect from scratch three times over. The connection is now kept open
    // for a short idle window after each successful call instead, guarded by the same _cameraLock as
    // everything else. It still auto-disconnects on its own (IdleDisconnectDelay) rather than staying open
    // indefinitely: whether PC/Connect mode blocks the camera's own physical controls is unconfirmed on
    // hardware (audit P1-3/section 9 item #7), so this keeps that exposure window short instead of removing
    // it outright, and never leaves the camera connected across a true idle period (walking away, switching
    // to Settings) the way a "connect once at startup" design would.
    private static readonly TimeSpan IdleDisconnectDelay = TimeSpan.FromSeconds(5);

    private (IPentaxTransport Transport, PentaxCamera Camera)? _activeConnection;

    private Timer? _idleDisconnectTimer;

    private DateTime _lastActivityUtc;

    public event EventHandler<CameraLogEntry>? LogEmitted;

    /// <summary>Review 20 Nov 2026: set by the elevated camera helper - every captured or imported file is written only if its
    /// folder path holds no link at that moment (see <see cref="WriteCapturedFileAsync"/>). Off in-process.</summary>
    public bool RefuseLinksInOutputPath { get; init; }

    public PentaxPslrCameraService(ICameraConnectionOptionsProvider optionsProvider)
        : this(optionsProvider, new FileTraceLogger(), transportFactory: null, baseBudgetOverride: null)
    {
    }

    /// <summary>Release audit 27.11.2026 C1: the transport aborts a running SCSI exchange on cancel only when the field run sets
    /// <c>K200D_SCSI_ABORT_ON_CANCEL=1</c> (read by the process that talks to the camera - the camera helper, or an elevated app).
    /// ⚠ Hardware-unverified: what a mid-transfer abort leaves the K200D in; until a field run has seen it, cancel waits for the
    /// running command.</summary>
    internal static bool AbortExchangeOnCancel(Func<string, string?> environment) =>
        environment("K200D_SCSI_ABORT_ON_CANCEL")?.Trim() == "1";

    internal PentaxPslrCameraService(
        ICameraConnectionOptionsProvider optionsProvider,
        IPslrTracer tracer,
        Func<IPentaxTransport>? transportFactory,
        TimeSpan? baseBudgetOverride)
    {
        _optionsProvider = optionsProvider;
        _tracer = tracer;
        _transportFactory = transportFactory
                            ?? (() => new WindowsScsiTransport(_tracer, abortExchangeOnCancel: AbortExchangeOnCancel(Environment.GetEnvironmentVariable)));
        _baseBudgetOverride = baseBudgetOverride;
        if (_tracer is FileTraceLogger { LogFilePath: { } path })
        {
            Log(CameraLogLevel.Info, $"Protocol trace log: {path}");
        }
    }

    /// <summary>Called from <c>App.OnExit</c> via the DI container's own dispose, after
    /// <c>MainWindow.Closing</c> has already waited for any in-flight operation to finish. Still bounded (6s)
    /// rather than waited on indefinitely: a kept-alive connection left open at exit must not become the reason
    /// the app hangs on shutdown. The close now runs under <see cref="_cameraLock"/> like every other close
    /// (audit 15 Nov 2026 F-06) - it used to race the idle-disconnect timer, or an operation still finishing,
    /// for the same connection; if the lock isn't free within the window, the disconnect is skipped rather
    /// than run concurrently with whatever holds it.</summary>
    public void Dispose()
    {
        _idleDisconnectTimer?.Dispose();

        try
        {
            Task.Run(async () =>
            {
                if (!await _cameraLock.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false))
                {
                    Debug.WriteLine("PentaxPslrCameraService.Dispose: camera still busy, skipping the disconnect.");
                    return;
                }

                try
                {
                    await CloseActiveConnectionAsync().ConfigureAwait(false);
                }
                finally
                {
                    _cameraLock.Release();
                }
            }).Wait(TimeSpan.FromSeconds(6));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"PentaxPslrCameraService.Dispose: best-effort disconnect failed: {ex}");
        }

        (_tracer as IDisposable)?.Dispose();
    }

    private void Log(CameraLogLevel level, string message) =>
        LogEmitted?.Invoke(this, new CameraLogEntry(DateTimeOffset.Now, level, message));

    /// <summary>FR v1.0 FR-CAP-03 (21 Nov 2026): marks the capture entering <paramref name="stage"/> - a log line the app also
    /// reads to show which stage a running capture is in. Sends nothing to the camera.</summary>
    private void Stage(CaptureStage stage, string what) =>
        LogEmitted?.Invoke(this, new CameraLogEntry(DateTimeOffset.Now, CameraLogLevel.Info, $"Capture: {what}.") { Stage = stage });
}
