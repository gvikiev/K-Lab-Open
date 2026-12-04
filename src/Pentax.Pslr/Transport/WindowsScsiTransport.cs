using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Pentax.Pslr.Diagnostics;

namespace Pentax.Pslr.Transport;

/// <summary>
/// SCSI Pass-Through transport for Windows, ported from pkTriggerCord's pslr_scsi_win.c. The camera must be
/// in USB Mass Storage ([PC]) mode - it then shows up as a disk, and commands are sent as vendor-specific
/// SCSI CDBs via <c>IOCTL_SCSI_PASS_THROUGH_DIRECT</c>. This requires the process to run elevated; without
/// it, <c>DeviceIoControl</c> fails with access denied.
///
/// Not thread-safe: exchanges must be strictly sequential (the protocol requires that anyway - see
/// <c>PentaxPslrCameraService</c>'s lock). <see cref="DisposeAsync"/> is idempotent.
///
/// The camera is found by SCSI Inquiry data (vendor/product strings), not by a fixed drive letter, since
/// Windows assigns whatever letter is free - see <see cref="FindCamera"/>. Confirmed against a real K200D
/// (audit P1-9/section 9): it enumerates as a USB Mass Storage disk reporting Vendor="PENTAX",
/// Product="DSC_K200D", GetDriveType()==DRIVE_REMOVABLE - exactly what <see cref="TryIdentifyAsPentax"/> and
/// the drive-type pre-filter below expect, and IOCTL_STORAGE_QUERY_PROPERTY itself needs no elevation (only
/// the actual pass-through IOCTL in <see cref="Exchange"/> does).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsScsiTransport : IPentaxTransport, IDevicePresence
{
    private const uint ScsiTimeoutSeconds = 10;

    // Every control-ish response (status dumps up to 408 bytes, segment info, identity, etc.) is small
    // enough to dump in full; only raw 64KB image-data blocks get truncated, since hex-dumping those would
    // make the log file enormous for no diagnostic benefit (it's pixel/entropy data, not protocol state).
    private const int MaxTraceDataBytes = 2048;

    /// <summary>SCSI CDB function byte (position 1) -> human label, purely for trace readability.</summary>
    private static string DescribeFunction(byte functionByte) => functionByte switch
    {
        0x4F => "SendArguments",
        0x24 => "SendCommand",
        0x26 => "GetStatus",
        0x49 => "ReadResult",
        _ => $"0x{functionByte:X2}"
    };

    // STORAGE_DEVICE_DESCRIPTOR reads start with this buffer and retry once at the size the header asks for
    // (DeepSeek audit 15 Nov 2026 P3-2), capped so a garbage header can't trigger a huge allocation.
    private const int InitialDescriptorBytes = 512;
    private const int MaxDescriptorBytes = 64 * 1024;

    private readonly IPslrTracer _tracer;
    private readonly bool _throwOnNonZeroScsiStatus;
    private SafeFileHandle? _handle;

    // One pinned I/O buffer for the lifetime of the transport, grown on demand (audit 15 Nov 2026 P-04 /
    // DeepSeek P1-3) - every exchange used to allocate a fresh pinned array on the Pinned Object Heap, ~1300+
    // of them per PEF download plus one per 50ms status poll. Safe only because exchanges are strictly
    // sequential: this transport, like PslrSession and PentaxCamera above it, is not thread-safe, and
    // PentaxPslrCameraService serializes every use of it on one lock.
    private byte[] _ioBuffer = GC.AllocateArray<byte>(64, pinned: true);

    /// <param name="tracer">Optional protocol tracer - see <see cref="IPslrTracer"/>.</param>
    /// <param name="throwOnNonZeroScsiStatus">Diagnostic escape hatch only - never set this false in the
    /// production app. When true (the default, and the only mode the WPF app uses), a non-zero ScsiStatus
    /// throws immediately (audit P0-4). Set it false only to test, on a real camera, whether a given
    /// non-zero ScsiStatus is a genuine device-side error or a spurious CHECK CONDITION from the USB mass-
    /// storage stack that doesn't actually stop the camera from processing the command underneath it - the
    /// exchange is still traced and still validated for Win32 success/DataTransferLength either way, just
    /// without the hard stop on ScsiStatus itself.</param>
    /// <param name="abortExchangeOnCancel">Release audit 27.11.2026 C1: when true, a cancellation aborts the running SCSI exchange
    /// mid-transfer (<see cref="SynchronousIoCanceller"/>). Off by default, because what that does to a K200D is not known yet: a
    /// cancellation then takes effect before the next command, and a running exchange ends normally or at its timeout. Opt-in
    /// for the field run only.</param>
    public WindowsScsiTransport(IPslrTracer? tracer = null, bool throwOnNonZeroScsiStatus = true, bool abortExchangeOnCancel = false)
    {
        _tracer = tracer ?? NullPslrTracer.Instance;
        _throwOnNonZeroScsiStatus = throwOnNonZeroScsiStatus;
        AbortsExchangeOnCancel = abortExchangeOnCancel;
    }

    /// <summary>Release audit 27.11.2026 C1: whether a cancellation aborts a running exchange (opt-in) or waits for it (default).</summary>
    public bool AbortsExchangeOnCancel { get; }

    public bool IsConnected => _handle is { IsInvalid: false, IsClosed: false };

    // The drive letter the camera was found on, for IsDevicePresent; 0 while not connected.
    private volatile char _driveLetter;

    public Task ConnectAsync(CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            var handle = FindCamera(cancellationToken, out var openFailure, out var letter)
                ?? throw new PentaxTransportException(
                    openFailure == PentaxVolumeOpenFailure.None && IsPentaxOnUsbWithoutDrive()
                        ? CameraInPtpModeMessage
                        : CameraNotFoundMessage(openFailure));

            // A repeated ConnectAsync used to overwrite _handle and leak the previous one (audit 15 Nov 2026
            // F-11).
            var previous = Interlocked.Exchange(ref _handle, handle);
            previous?.Dispose();
            _driveLetter = letter;
        }, cancellationToken);

    /// <summary>
    /// Review 21 Nov 2026: the camera's volume is still mounted when <c>GetDriveType</c> still reports its drive letter as
    /// removable - the same unprivileged mount-manager call <see cref="FindCamera"/> uses; nothing is sent to the device.
    /// A pulled cable or a camera switched off removes the volume, and the letter then reports "no root directory".
    /// ⚠ Hardware-unverified: how quickly Windows drops the K200D's volume after the cable is pulled mid-Bulb.
    /// </summary>
    public bool? IsDevicePresent()
    {
        var letter = _driveLetter;
        if (letter == '\0' || !IsConnected)
        {
            return null;
        }

        return NativeMethods.GetDriveType($@"{letter}:\") == NativeMethods.DriveRemovable;
    }

    public Task ScsiWriteAsync(ReadOnlyMemory<byte> cdb, ReadOnlyMemory<byte> data, CancellationToken cancellationToken) =>
        Task.Run(() => Exchange(cdb, data, 0, NativeMethods.ScsiIoctlDataOut, cancellationToken), cancellationToken);

    public Task<byte[]> ScsiReadAsync(ReadOnlyMemory<byte> cdb, int length, CancellationToken cancellationToken) =>
        Task.Run(() => Exchange(cdb, ReadOnlyMemory<byte>.Empty, length, NativeMethods.ScsiIoctlDataIn, cancellationToken), cancellationToken);

    public ValueTask DisposeAsync()
    {
        _handle?.Dispose();
        _handle = null;
        _driveLetter = '\0';
        return ValueTask.CompletedTask;
    }

    private byte[] Exchange(
        ReadOnlyMemory<byte> cdbMemory, ReadOnlyMemory<byte> dataOut, int dataInLength, byte direction, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_handle is null)
        {
            throw new InvalidOperationException("Transport is not connected. Call ConnectAsync first.");
        }

        if (cdbMemory.Length != 8)
        {
            throw new ArgumentException("A Pentax SCSI command (CDB) must be exactly 8 bytes.", nameof(cdbMemory));
        }

        var bufferLength = direction == NativeMethods.ScsiIoctlDataIn ? dataInLength : dataOut.Length;

        // GC.AllocateArray(..., pinned: true) gives a pinnable managed buffer - no Marshal.AllocHGlobal/
        // Marshal.Copy round-trip. It is reused across exchanges (see _ioBuffer) and zeroed over the used
        // length first, so - exactly like the fresh zero-initialized array this replaced - the tail of a short
        // DataIn transfer reads back as zeros, never as a previous exchange's bytes.
        if (_ioBuffer.Length < bufferLength)
        {
            _ioBuffer = GC.AllocateArray<byte>(bufferLength, pinned: true);
        }

        var io = _ioBuffer;
        var ioSpan = io.AsSpan(0, bufferLength);
        ioSpan.Clear();
        var dataBuffer = bufferLength > 0 ? Marshal.UnsafeAddrOfPinnedArrayElement(io, 0) : IntPtr.Zero;

        if (direction == NativeMethods.ScsiIoctlDataOut && bufferLength > 0)
        {
            dataOut.Span.CopyTo(ioSpan);
        }

        var sptdwb = new NativeMethods.ScsiPassThroughWithBuffer
        {
            Sptd = new NativeMethods.ScsiPassThroughDirect
            {
                Length = NativeMethods.ScsiPassThroughDirectSize,
                ScsiStatus = 0,
                PathId = 0,
                TargetId = 0,
                Lun = 0,
                CdbLength = 8,
                SenseInfoLength = 32,
                DataIn = direction,
                DataTransferLength = (uint)bufferLength,
                TimeOutValue = ScsiTimeoutSeconds,
                DataBuffer = dataBuffer,
                SenseInfoOffset = NativeMethods.SenseBufOffset
            },
            Filler = 0
        };
        cdbMemory.Span.CopyTo(sptdwb.Sptd.Cdb);

        // Audit 15 Nov 2026 P-01: the hex dumps below are only built when someone is actually listening.
        var tracing = _tracer.IsEnabled;
        if (tracing)
        {
            var directionLabel = direction == NativeMethods.ScsiIoctlDataIn ? "IN " : "OUT";
            var functionLabel = DescribeFunction(cdbMemory.Span[1]);
            _tracer.Trace(direction == NativeMethods.ScsiIoctlDataOut && bufferLength > 0
                ? $"CDB {directionLabel} {functionLabel} {Convert.ToHexString(cdbMemory.Span)} data={FormatData(ioSpan)}"
                : $"CDB {directionLabel} {functionLabel} {Convert.ToHexString(cdbMemory.Span)} len={bufferLength}");
        }

        var started = Stopwatch.GetTimestamp();
        var sptdSize = NativeMethods.ScsiPassThroughWithBufferSize;
        bool ok;
        int error;
        // Release audit 27.11.2026 C1: the mid-transfer abort only when opted in; by default the token is not registered here.
        using (AbortsExchangeOnCancel ? new SynchronousIoCanceller(cancellationToken) : default)
        {
            ok = NativeMethods.DeviceIoControl(
                _handle, NativeMethods.IoctlScsiPassThroughDirect,
                ref sptdwb, sptdSize, ref sptdwb, sptdSize, out _, IntPtr.Zero);
            error = ok ? 0 : Marshal.GetLastWin32Error();
        }

        var elapsedMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        if (!ok)
        {
            if (tracing)
            {
                _tracer.Trace($"  -> DeviceIoControl failed in {elapsedMs} ms, Win32 error {error}");
            }

            if (error == ErrorOperationAborted && cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException("The SCSI exchange was cancelled while in flight.", cancellationToken);
            }

            throw new PentaxTransportException(PassThroughFailureMessage(error));
        }

        // Sense is logged unconditionally (not just on a non-zero ScsiStatus) - audit section 9 item #2
        // explicitly wants ScsiStatus/sense visible on every exchange, including the "healthy" ones, to
        // build confidence that a non-zero status elsewhere genuinely means something.
        if (tracing)
        {
            _tracer.Trace($"  -> ScsiStatus=0x{sptdwb.Sptd.ScsiStatus:X2} DataTransferLength={sptdwb.Sptd.DataTransferLength} " +
                          $"in {elapsedMs} ms sense={Convert.ToHexString(sptdwb.SenseBuf)}");
        }

        if (sptdwb.Sptd.ScsiStatus != 0)
        {
            if (_throwOnNonZeroScsiStatus)
            {
                throw new PentaxTransportException(
                    $"SCSI command failed with status 0x{sptdwb.Sptd.ScsiStatus:X2} " +
                    $"(sense: {Convert.ToHexString(sptdwb.SenseBuf)}).");
            }

            _tracer.Trace("  -> throwOnNonZeroScsiStatus=false: continuing despite the non-zero status (diagnostic mode only).");
        }

        if (direction == NativeMethods.ScsiIoctlDataIn && bufferLength > 0)
        {
            if (sptdwb.Sptd.DataTransferLength != (uint)bufferLength)
            {
                if (_throwOnNonZeroScsiStatus)
                {
                    throw new PentaxTransportException(
                        $"Short SCSI transfer: expected {bufferLength} bytes, the device returned " +
                        $"{sptdwb.Sptd.DataTransferLength}.");
                }

                _tracer.Trace($"  -> throwOnNonZeroScsiStatus=false: short transfer (expected {bufferLength}, " +
                              $"got {sptdwb.Sptd.DataTransferLength}) - returning what we have anyway (diagnostic mode only).");
            }

            if (tracing)
            {
                _tracer.Trace($"  <- data={FormatData(ioSpan)}");
            }

            // The caller keeps the result (a status dump, a 64KB image block), so it gets its own ordinary,
            // unpinned copy - the pinned buffer itself is reused by the next exchange.
            return ioSpan.ToArray();
        }

        return [];
    }

    /// <summary>Win32 <c>ERROR_ACCESS_DENIED</c>.</summary>
    internal const int ErrorAccessDenied = 5;

    /// <summary>Win32 <c>ERROR_NO_SUCH_DEVICE</c> and <c>ERROR_DEVICE_NOT_CONNECTED</c>.</summary>
    private const int ErrorNoSuchDevice = 433;
    private const int ErrorDeviceNotConnected = 1167;

    /// <summary>ERROR_SHARING_VIOLATION: another process has the volume open in a way that excludes ours.</summary>
    internal const int ErrorSharingViolation = 32;

    /// <summary>
    /// Shown when Windows refuses the camera to a non-elevated process (roadmap A3 / 4.2): either the
    /// pass-through IOCTL itself, or the read/write open of a volume that already identified as a Pentax.
    /// Only the wording changed - the transport's behaviour on the failure is the same as before. Release audit
    /// 27.11.2026 B1: the app runs at normal rights and the elevated camera helper does the SCSI work, so the hint
    /// names the helper's Windows prompt instead of "run the app as Administrator".
    /// </summary>
    internal const string AccessDeniedMessage =
        "Access denied to the camera (Windows error 5). The camera helper needs administrator rights - " +
        "accept the Windows prompt (SCSI pass-through requires elevation).";

    /// <summary>Message for a failed <c>IOCTL_SCSI_PASS_THROUGH_DIRECT</c> (roadmap A3 / 4.2).</summary>
    private const int ErrorOperationAborted = 995;

    /// <summary>
    /// Audit 15 Nov 2026 F-10: lets a cancellation interrupt the blocking <c>DeviceIoControl</c> of this exchange
    /// instead of waiting out <see cref="ScsiTimeoutSeconds"/>. While the exchange runs, cancelling the token calls
    /// <c>CancelSynchronousIo</c> on the thread that issued it; the IOCTL then fails with ERROR_OPERATION_ABORTED and
    /// <see cref="Exchange"/> turns that into <see cref="OperationCanceledException"/>. Disposing first unregisters
    /// (waiting for a callback already running), so the cancel can never hit a later I/O on the same pool thread.
    /// <para>
    /// ⚠ Hardware-unverified: whether the storage stack aborts a SCSI pass-through to the K200D promptly, and what state
    /// the body is in after a command aborted mid-transfer. The caller's own clean-up (the camera service disconnects
    /// on a fresh token in its finally) is the same as after a timeout. If the driver ignores the cancel, the
    /// exchange simply ends at its normal timeout, as before. Release audit 27.11.2026 C1: used only when the transport was made
    /// with <c>abortExchangeOnCancel: true</c> (off by default until a field run has seen it on a K200D).
    /// </para>
    /// </summary>
    private readonly struct SynchronousIoCanceller : IDisposable
    {
        private readonly IntPtr _thread;
        private readonly CancellationTokenRegistration _registration;

        public SynchronousIoCanceller(CancellationToken cancellationToken)
        {
            _thread = IntPtr.Zero;
            _registration = default;
            if (!cancellationToken.CanBeCanceled)
            {
                return;
            }

            _thread = NativeMethods.OpenThread(NativeMethods.ThreadTerminate, false, NativeMethods.GetCurrentThreadId());
            if (_thread == IntPtr.Zero)
            {
                return;
            }

            var thread = _thread;
            _registration = cancellationToken.Register(() => NativeMethods.CancelSynchronousIo(thread));
        }

        public void Dispose()
        {
            _registration.Dispose();
            if (_thread != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(_thread);
            }
        }
    }

    internal static string PassThroughFailureMessage(int win32Error) => win32Error switch
    {
        ErrorAccessDenied => AccessDeniedMessage,
        // Field run 1 Dec 2026: a pulled cable is 433 - administrator rights have nothing to do with it.
        ErrorNoSuchDevice or ErrorDeviceNotConnected =>
            $"SCSI pass-through failed (Win32 error {win32Error}). The camera was disconnected.",
        _ => $"SCSI pass-through failed (Win32 error {win32Error}). This usually means the process " +
             "isn't running with administrator rights, or the camera was disconnected."
    };

    /// <summary>
    /// Message for a <see cref="ConnectAsync"/> that found no usable camera (roadmap A3 / 4.2).
    /// <paramref name="accessDeniedOnPentaxVolume"/> is true only when a volume already identified itself as
    /// a Pentax and its read/write open then failed with error 5 - access denied on any other volume (a
    /// flash drive or card reader on the read/write fallback probe, audit 15 Nov 2026 F-04) never produces
    /// the administrator message.
    /// </summary>
    internal static string CameraNotFoundMessage(bool accessDeniedOnPentaxVolume) =>
        CameraNotFoundMessage(accessDeniedOnPentaxVolume ? PentaxVolumeOpenFailure.AccessDenied : PentaxVolumeOpenFailure.None);

    /// <summary>FR v1.0 FR-CON-06 (21 Nov 2026): the volume said "PENTAX" but could not be opened read/write. Error 5 means
    /// elevation (roadmap A3 / 4.2); error 32 (sharing violation) means another program holds the volume open.
    /// ⚠ Hardware-unverified: which programs hold a K200D volume that way, and whether Windows reports 32 for it.</summary>
    internal static string CameraNotFoundMessage(PentaxVolumeOpenFailure failure) => failure switch
    {
        PentaxVolumeOpenFailure.AccessDenied => AccessDeniedMessage,
        PentaxVolumeOpenFailure.InUse =>
            "The camera's drive is in use by another program (Windows error 32). Close Explorer windows, photo importers or "
            + "backup tools that show the camera's drive, wait for an antivirus scan of it to finish, then try again.",
        _ => "No Pentax camera found. Check that it's connected, powered on, and set to " +
             "USB Connection = PC (Mass Storage) in the camera's Set-up menu - not PTP."
    };

    /// <summary>1 Dec 2026 (register P6, real body set to PictBridge, the top panel shows "Pb"): Windows lists the camera as a
    /// portable device and there is no drive. Starts like <see cref="CameraNotFoundMessage"/> so the failure class stays the same.</summary>
    internal const string CameraInPtpModeMessage =
        "No Pentax camera found. The camera is connected but is in PictBridge (PTP) mode - its top panel shows Pb. "
        + "Set USB Connection = PC (Mass Storage) in the camera's Set-up menu, then unplug and plug the cable again.";

    private const string PentaxUsbVendorFilter = "VID_0A17";

    /// <summary>Whether a Pentax (USB vendor 0A17) device is on the bus now. Asked only after no drive matched, so a hit means
    /// the camera is there but not in Mass Storage mode. Reads the present USB device IDs; opens nothing. False when it cannot tell.</summary>
    internal static bool IsPentaxOnUsbWithoutDrive()
    {
        try
        {
            const uint flags = NativeMethods.CmGetIdListFilterEnumerator | NativeMethods.CmGetIdListFilterPresent;
            if (NativeMethods.CmGetDeviceIdListSize(out var length, "USB", flags) != 0 || length < 2 || length > 1 << 20)
            {
                return false;
            }

            var buffer = new char[length];
            if (NativeMethods.CmGetDeviceIdList("USB", buffer, length, flags) != 0)
            {
                return false;
            }

            return ContainsPentaxDeviceId(new string(buffer));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Whether a double-NUL-separated device ID list holds a Pentax USB device.</summary>
    internal static bool ContainsPentaxDeviceId(string multiSz) =>
        multiSz.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Any(id => id.Contains(PentaxUsbVendorFilter, StringComparison.OrdinalIgnoreCase));

    private static string FormatData(ReadOnlySpan<byte> data) =>
        data.Length > MaxTraceDataBytes
            ? $"{Convert.ToHexString(data[..MaxTraceDataBytes])}... ({data.Length} bytes total, truncated)"
            : Convert.ToHexString(data);

    /// <summary>
    /// Enumerates drive letters C..Z, opens each as a raw device, and queries its SCSI Inquiry data
    /// (vendor/product strings) via <c>IOCTL_STORAGE_QUERY_PROPERTY</c> to find a Pentax camera - mirrors
    /// get_drives()/get_drive_info() in pslr_scsi_win.c, replacing letter iteration with identification by
    /// vendor string so the app never depends on a specific drive letter being assigned.
    ///
    /// Skips anything <c>GetDriveType</c> doesn't report as removable media before even opening the volume -
    /// confirmed safe against a real K200D (audit P1-9/section 9: it always reports DRIVE_REMOVABLE in Mass
    /// Storage mode), and this is a read-only, unprivileged Win32 call that cheaply skips fixed internal
    /// drives (which this loop would otherwise open and query one by one, pointlessly, up to Z:).
    ///
    /// Each removable volume is first probed through a handle opened with no data access (audit 15 Nov 2026
    /// F-04): the user's own flash drives and card readers used to be opened read/write, from an elevated
    /// process, on every connect attempt. IOCTL_STORAGE_QUERY_PROPERTY is documented to work on such a handle;
    /// only the volume that identifies as a Pentax is then reopened read/write for pass-through.
    /// ⚠ Hardware-unverified: that the K200D's mass-storage stack answers the query on a zero-access handle -
    /// so when the probe can't run the query at all (as opposed to answering "not a Pentax"), this falls back
    /// to the old read/write probe for that one volume rather than risk never finding the camera.
    /// </summary>
    /// <param name="accessDeniedOnPentaxVolume">Set when a volume identified as a Pentax but its read/write
    /// open failed with <see cref="ErrorAccessDenied"/> - see <see cref="CameraNotFoundMessage"/>.</param>
    /// <param name="driveLetter">The matched volume's letter (0 when none matched) - see <see cref="IsDevicePresent"/>.</param>
    private SafeFileHandle? FindCamera(CancellationToken cancellationToken, out PentaxVolumeOpenFailure openFailure, out char driveLetter)
    {
        openFailure = PentaxVolumeOpenFailure.None;
        driveLetter = '\0';
        for (var letter = 'C'; letter <= 'Z'; letter++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var path = $@"\\.\{letter}:";
            if (NativeMethods.GetDriveType($@"{letter}:\") != NativeMethods.DriveRemovable)
            {
                continue;
            }

            // The zero-access probe can't run the query at all -> fall back to the read/write probe this
            // transport always used, for this one volume only (see the ⚠ note above).
            var identity = ProbeIdentity(path, desiredAccess: 0)
                           ?? ProbeIdentity(path, NativeMethods.GenericRead | NativeMethods.GenericWrite);
            if (identity is not { } id || !IsPentax(id.Vendor))
            {
                continue;
            }

            var handle = OpenVolume(path, NativeMethods.GenericRead | NativeMethods.GenericWrite);
            if (handle.IsInvalid)
            {
                // Read immediately after CreateFileW, before anything else can overwrite the last error.
                // Roadmap A3 / 4.2: only this volume already said "PENTAX", so error 5 here means elevation.
                var openError = Marshal.GetLastWin32Error();
                handle.Dispose();
                if (openError == ErrorAccessDenied)
                {
                    openFailure = PentaxVolumeOpenFailure.AccessDenied;
                    _tracer.Trace($"FindCamera: {letter}: identified as Pentax but read/write open was denied (Win32 error 5).");
                }
                else if (openError == ErrorSharingViolation && openFailure == PentaxVolumeOpenFailure.None)
                {
                    openFailure = PentaxVolumeOpenFailure.InUse;
                    _tracer.Trace($"FindCamera: {letter}: identified as Pentax but another program holds it (Win32 error 32).");
                }

                continue;
            }

            _tracer.Trace($"FindCamera: matched {letter}: (vendor='{id.Vendor}', product='{id.Product}')");
            driveLetter = letter;
            // No token here (final review 21 Nov 2026): a cancel between opening the handle and returning it leaked the handle.
            // The scan is a few zero-access probes - quick enough to finish.
            OtherPentaxVolumes = FindOtherPentaxVolumes(letter, CancellationToken.None);
            return handle;
        }

        _tracer.Trace("FindCamera: no removable drive identified as a Pentax camera.");
        return null;
    }

    /// <summary>FR v1.0 FR-CON-07 (21 Nov 2026): further removable volumes after <paramref name="used"/> that identify as a
    /// Pentax - a second camera, or a second Pentax drive. Zero-access probe only (no read/write open, nothing sent to a
    /// device). The app works with one camera; the caller says which one it uses. ⚠ Hardware-unverified with two bodies.</summary>
    private List<char> FindOtherPentaxVolumes(char used, CancellationToken cancellationToken)
    {
        var others = new List<char>();
        for (var letter = (char)(used + 1); letter <= 'Z'; letter++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (NativeMethods.GetDriveType($@"{letter}:\") == NativeMethods.DriveRemovable
                && ProbeIdentity($@"\\.\{letter}:", desiredAccess: 0) is { } id && IsPentax(id.Vendor))
            {
                others.Add(letter);
                _tracer.Trace($"FindCamera: {letter}: is another Pentax volume (vendor='{id.Vendor}', product='{id.Product}') - not used.");
            }
        }

        return others;
    }

    /// <summary>
    /// K-Lab camera link (24 Nov 2026): is any removable volume a Pentax? The same unprivileged checks
    /// <see cref="FindCamera"/> starts with - <c>GetDriveType</c> and the zero-access IOCTL_STORAGE_QUERY_PROPERTY - and nothing
    /// more: no read/write open, no SCSI command to the device, no elevation. True: a volume says "PENTAX". False: none does and
    /// every removable volume answered. Null: no Pentax found but a removable volume could not be queried (the ⚠ case above,
    /// where <see cref="FindCamera"/> falls back to a read/write open this check never makes).
    /// ⚠ Hardware-unverified: that the K200D answers the zero-access query (see <see cref="FindCamera"/>).
    /// </summary>
    public static bool? IsPentaxVolumePresent()
    {
        var unanswered = false;
        for (var letter = 'C'; letter <= 'Z'; letter++)
        {
            if (NativeMethods.GetDriveType($@"{letter}:\") != NativeMethods.DriveRemovable)
            {
                continue;
            }

            if (ProbeIdentity($@"\\.\{letter}:", desiredAccess: 0) is not { } id)
            {
                unanswered = true;
                continue;
            }

            if (IsPentax(id.Vendor))
            {
                return true;
            }
        }

        return unanswered ? null : false;
    }

    /// <summary>Other Pentax volumes seen by the last successful connect (see <see cref="FindOtherPentaxVolumes"/>).</summary>
    public IReadOnlyList<char> OtherPentaxVolumes { get; private set; } = [];

    /// <summary>The letter of the volume in use; '\0' while not connected.</summary>
    public char DriveLetter => _driveLetter;

    private static SafeFileHandle OpenVolume(string path, uint desiredAccess) =>
        NativeMethods.CreateFileW(
            path,
            desiredAccess,
            NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
            IntPtr.Zero,
            NativeMethods.OpenExisting,
            0,
            IntPtr.Zero);

    /// <summary>Vendor/product of the volume at <paramref name="path"/>, or null when it can't be opened with
    /// <paramref name="desiredAccess"/> or doesn't answer IOCTL_STORAGE_QUERY_PROPERTY.</summary>
    private static (string Vendor, string Product)? ProbeIdentity(string path, uint desiredAccess)
    {
        using var handle = OpenVolume(path, desiredAccess);
        if (handle.IsInvalid)
        {
            return null;
        }

        return TryQueryIdentity(handle, out var vendor, out var product) ? (vendor, product) : null;
    }

    private static bool IsPentax(string vendor) => vendor.Contains("PENTAX", StringComparison.OrdinalIgnoreCase);

    private static bool TryQueryIdentity(SafeFileHandle handle, out string vendor, out string product)
    {
        // STORAGE_PROPERTY_QUERY { DWORD PropertyId; DWORD QueryType; BYTE AdditionalParameters[1]; }
        // PropertyId = StorageDeviceProperty (0), QueryType = PropertyStandardQuery (0).
        var query = new byte[12];

        vendor = string.Empty;
        product = string.Empty;

        var descriptor = new byte[InitialDescriptorBytes];
        if (!NativeMethods.DeviceIoControl(
                handle, NativeMethods.IoctlStorageQueryProperty,
                query, (uint)query.Length, descriptor, (uint)descriptor.Length, out _, IntPtr.Zero))
        {
            return false;
        }

        // The header's Size field is the full descriptor length: a device with many raw properties can report
        // more than the first buffer held, leaving the vendor/product offsets pointing past it.
        var requiredSize = DescriptorRequiredSize(descriptor);
        if (requiredSize > descriptor.Length && requiredSize <= MaxDescriptorBytes)
        {
            descriptor = new byte[requiredSize];
            if (!NativeMethods.DeviceIoControl(
                    handle, NativeMethods.IoctlStorageQueryProperty,
                    query, (uint)query.Length, descriptor, (uint)descriptor.Length, out _, IntPtr.Zero))
            {
                return false;
            }
        }

        (vendor, product) = ParseDeviceDescriptor(descriptor);
        return true;
    }

    /// <summary>STORAGE_DEVICE_DESCRIPTOR.Size (DWORD at offset 4), clamped to int.</summary>
    private static int DescriptorRequiredSize(ReadOnlySpan<byte> descriptor) =>
        descriptor.Length < 8 ? 0 : (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(descriptor[4..8]), int.MaxValue);

    /// <summary>
    /// Reads the vendor/product ASCII strings out of a STORAGE_DEVICE_DESCRIPTOR buffer. Field offsets are
    /// the standard, stable Windows DDK layout (Version, Size, DeviceType, DeviceTypeModifier,
    /// RemovableMedia, CommandQueueing, VendorIdOffset, ProductIdOffset, ProductRevisionOffset,
    /// SerialNumberOffset, BusType, RawPropertiesLength, RawDeviceProperties[]).
    /// </summary>
    private static (string Vendor, string Product) ParseDeviceDescriptor(byte[] descriptor)
    {
        var vendorIdOffset = BinaryPrimitives.ReadUInt32LittleEndian(descriptor.AsSpan(12, 4));
        var productIdOffset = BinaryPrimitives.ReadUInt32LittleEndian(descriptor.AsSpan(16, 4));

        return (ReadAsciiZ(descriptor, vendorIdOffset), ReadAsciiZ(descriptor, productIdOffset));
    }

    private static string ReadAsciiZ(byte[] buffer, uint offset)
    {
        if (offset == 0 || offset >= buffer.Length)
        {
            return string.Empty;
        }

        var end = (int)offset;
        while (end < buffer.Length && buffer[end] != 0)
        {
            end++;
        }

        return Encoding.ASCII.GetString(buffer, (int)offset, end - (int)offset).Trim();
    }
}
