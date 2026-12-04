using System.Buffers.Binary;
using Pentax.Pslr.Diagnostics;
using Pentax.Pslr.Download;
using Pentax.Pslr.Models;
using Pentax.Pslr.Protocol;
using Pentax.Pslr.Transport;

namespace Pentax.Pslr.Commands;

/// <summary>
/// High-level camera operations built on <see cref="PslrSession"/>. <see cref="ConnectAsync"/> and
/// <see cref="DisconnectAsync"/> are a direct port of pslr.c's <c>pslr_connect()</c>/<c>pslr_disconnect()</c>
/// handshake for cameras with <see cref="ICameraProfile.OldScsiCommand"/> == false (K200D included).
/// </summary>
public sealed class PentaxCamera : IAsyncDisposable
{
    // Command groups/numbers from pentax_scsi_protocol.md section 3.
    private const byte GroupSystem = 0x00;
    private const byte GroupBuffer = 0x02;
    private const byte GroupSegment = 0x04;
    private const byte GroupDownload = 0x06;
    private const byte GroupAction = 0x10;
    private const byte GroupSettings = 0x18;

    private const byte CmdSetConnectMode = 0x00;
    private const byte CmdGetStatus = 0x01;
    private const byte CmdGetIdentity = 0x04;
    private const byte CmdGetFullStatus = 0x08;
    private const byte CmdDspTaskWuReq = 0x09;

    /// <summary>Command group 0x01 ("System", continued) - only used for `[01 01] Get Firmware Version`.</summary>
    private const byte GroupSystemContinued = 0x01;
    private const byte CmdGetFirmwareVersion = 0x01; // [01 01]
    private const byte CmdReadDateTime = 0x06; // group 0x20, [20 06]

    private const byte CmdGetBufferStatus = 0x00;
    private const byte CmdSelectBuffer = 0x01;
    private const byte CmdDeleteBuffer = 0x03;

    private const byte CmdGetSegmentInfo = 0x00;
    private const byte CmdNextSegment = 0x01;

    private const byte CmdPrepareDownload = 0x00;

    private const byte CmdConnect = 0x0A; // X10_CONNECT
    private const byte CmdShutter = 0x05; // X10_SHUTTER
    private const byte CmdAeLock = 0x06; // X10_AE_LOCK
    private const byte CmdGreenButton = 0x07; // X10_GREEN
    private const byte CmdAeUnlock = 0x08; // X10_AE_UNLOCK
    private const byte CmdBulb = 0x0D; // X10_BULB
    private const byte CmdDustRemoval = 0x11; // X10_DUST

    private const byte SettingExposureMode = 0x01;
    private const byte SettingAeMeteringMode = 0x03;
    private const byte SettingFlashMode = 0x04;
    private const byte SettingAfMode = 0x05;
    private const byte SettingAfPointSelect = 0x06;
    private const byte SettingAfPoint = 0x07;
    private const byte SettingWhiteBalanceMode = 0x10;
    private const byte SettingWhiteBalanceAdjustment = 0x11;
    private const byte SettingImageFormat = 0x12;
    private const byte SettingIso = 0x15;
    private const byte SettingShutterSpeed = 0x16;
    private const byte SettingAperture = 0x17;
    private const byte SettingExposureCompensation = 0x18;
    private const byte SettingFlashExposureCompensation = 0x1A;
    private const byte SettingJpegStars = 0x13;
    private const byte SettingJpegResolution = 0x14;
    private const byte SettingJpegImageTone = 0x1B;
    private const byte SettingJpegSaturation = 0x20;
    private const byte SettingJpegSharpness = 0x21;
    private const byte SettingJpegContrast = 0x22;
    private const byte SettingJpegHue = 0x25;
    private const byte SettingDriveMode = 0x1C;
    private const byte SettingRawFormat = 0x1F;
    private const byte SettingColorSpace = 0x23;

    /// <summary>Group 0x20 ("Settings") used by firmware/datetime reads - distinct from group 0x18
    /// ("Change Camera Settings", <see cref="GroupSettings"/>) despite the similar doc section name.</summary>
    private const byte GroupSystemSettings = 0x20;

    private const int DownloadBlockSize = 65536; // BLKSZ in pslr.c
    private const int MaxSegmentBlocks = 9; // pslr.c's pslr_buffer_open loop bound
    private const long MaxImageBytes = 64L * 1024 * 1024; // a K200D DNG is 17 MB
    private const int MaxSegmentInfoRetries = 20; // pslr.c's ipslr_buffer_segment_info retry bound

    private readonly IPentaxTransport _transport;
    private readonly ICameraProfile _profile;
    private readonly PslrSession _session;

    /// <summary>True once step 2 of the connect handshake ([00 00] Set Connect Mode(1)) has been sent
    /// successfully - i.e. the camera may be sitting in PC/Connect mode even though <see cref="IsConnected"/>
    /// is still false because a later handshake step failed. <see cref="TryDisconnectAsync"/> uses this (not
    /// <see cref="IsConnected"/>) to decide whether a best-effort disconnect is worth attempting.</summary>
    private bool _connectModeEntered;

    /// <summary>Review 20 Nov 2026: a best-effort disconnect already ran on this instance, so <see cref="DisposeAsync"/>
    /// does not spend a second timeout on a link that just failed one.</summary>
    private bool _disconnectAttempted;

    public PentaxCamera(IPentaxTransport transport, ICameraProfile profile, IPslrTracer? tracer = null)
    {
        _transport = transport;
        _profile = profile;
        _session = new PslrSession(transport, profile, tracer);
    }

    private bool _isConnected;

    /// <summary>True after a successful <see cref="ConnectAsync"/> and until <see cref="DisconnectAsync"/> - and
    /// only while the transport underneath is still open (DeepSeek audit 15 Nov 2026 P2-7: a disposed
    /// transport used to leave this reading true). Still not a live USB-presence check: an unplugged camera
    /// keeps an open handle until the next exchange fails.</summary>
    public bool IsConnected
    {
        get => _isConnected && _transport.IsConnected;
        private set => _isConnected = value;
    }

    /// <summary>Opens the transport and runs the camera-level connect handshake (pslr_connect in pslr.c).
    /// Idempotent: a second call while already connected is a no-op.</summary>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (IsConnected)
        {
            return;
        }

        if (!_transport.IsConnected)
        {
            await _transport.ConnectAsync(cancellationToken).ConfigureAwait(false);
        }

        // 1. Wake/clear: a plain [00 01] Get Status read, result intentionally discarded.
        await _session.ExecuteWithResultAsync(GroupSystem, CmdGetStatus, null, cancellationToken).ConfigureAwait(false);

        // 2. [00 00] Set Connect Mode(1). From here on the camera may be sitting in PC/Connect mode even if a
        // later step throws, so a best-effort disconnect becomes worth attempting (see TryDisconnectAsync).
        await _session.ExecuteFireAndForgetAsync(GroupSystem, CmdSetConnectMode, [1], cancellationToken).ConfigureAwait(false);
        _connectModeEntered = true;

        // 3. Another [00 01] Get Status, discarded.
        await _session.ExecuteWithResultAsync(GroupSystem, CmdGetStatus, null, cancellationToken).ConfigureAwait(false);

        // 4. [00 04] Get Identity - verify this is the camera the profile was built for.
        var idBytes = await _session.ExecuteWithResultAsync(GroupSystem, CmdGetIdentity, null, cancellationToken).ConfigureAwait(false);
        if (idBytes.Length != 8)
        {
            throw new PentaxProtocolException($"Expected 8 bytes from Get Identity, got {idBytes.Length}.");
        }

        var id = ParseIdentity(idBytes);
        if (id != _profile.Id)
        {
            throw new PentaxProtocolException(
                $"Connected camera id 0x{id:X} does not match the configured profile '{_profile.Name}' (expected 0x{_profile.Id:X}).");
        }

        // 5. [00 08] Get Full Status - warms up camera state, result discarded here.
        await GetFullStatusRawAsync(cancellationToken).ConfigureAwait(false);

        // 6. [00 09] DSPTaskWUReq(2) - only for !old_scsi_command cameras (K200D).
        if (!_profile.OldScsiCommand)
        {
            await _session.ExecuteFireAndForgetAsync(GroupSystem, CmdDspTaskWuReq, [2], cancellationToken).ConfigureAwait(false);
            await GetFullStatusRawAsync(cancellationToken).ConfigureAwait(false);
        }

        // 7. [10 0A] Connect(1).
        await _session.ExecuteFireAndForgetAsync(GroupAction, CmdConnect, [1], cancellationToken).ConfigureAwait(false);

        // Old *ist-series cameras additionally need [00 05] Connect here - not implemented, no profile needs it yet.

        // Final full status read - this is the one callers actually get.
        await GetFullStatusRawAsync(cancellationToken).ConfigureAwait(false);

        IsConnected = true;
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await _session.ExecuteFireAndForgetAsync(GroupAction, CmdConnect, [0], cancellationToken, throwOnError: false).ConfigureAwait(false);
        await _session.ExecuteFireAndForgetAsync(GroupSystem, CmdSetConnectMode, [0], cancellationToken, throwOnError: false).ConfigureAwait(false);
        await _session.ExecuteWithResultAsync(GroupSystem, CmdGetStatus, null, cancellationToken).ConfigureAwait(false);
        IsConnected = false;
        _connectModeEntered = false;
    }

    /// <summary>Best-effort disconnect for cleanup paths (caller cancellation, an exception mid-operation, app
    /// shutdown): does nothing if the handshake never got far enough to put the camera in PC/Connect mode, and
    /// swallows transport/protocol failures and cancellation - the camera may already be powered off or
    /// physically unplugged, which is a perfectly fine outcome for "make sure we didn't leave it locked".
    /// Always call this with a fresh, short-lived <see cref="CancellationToken"/> of its own (never one that is
    /// already cancelled, e.g. the token whose expiry triggered the cleanup in the first place).</summary>
    public async Task TryDisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (!_connectModeEntered)
        {
            return;
        }

        _disconnectAttempted = true;
        try
        {
            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PentaxProtocolException or PentaxTransportException or OperationCanceledException)
        {
            // Best effort: the camera may have been disconnected/powered off already. Leave _connectModeEntered
            // as-is so a caller that retries TryDisconnectAsync will try again rather than assume success.
        }
    }

    /// <summary>`[00 08] Get Full Status`, parsed via the camera profile.</summary>
    public async Task<PslrStatus> GetFullStatusAsync(CancellationToken cancellationToken = default)
    {
        var raw = await GetFullStatusRawAsync(cancellationToken).ConfigureAwait(false);
        return _profile.ParseStatus(raw);
    }

    /// <summary>The unparsed status dump behind <see cref="GetFullStatusAsync"/> - for research tooling
    /// (roadmap 4.1's battery-offset hunt, <c>Pentax.Pslr.Diagnostics.StatusBufferAnalyzer</c>) that needs the
    /// raw bytes rather than only the fields <see cref="Models.ICameraProfile.ParseStatus"/> currently knows
    /// about. Not used by the WPF app's own camera service - that path only ever needs the parsed
    /// <see cref="PslrStatus"/>.</summary>
    public async Task<byte[]> GetFullStatusRawAsync(CancellationToken cancellationToken = default)
    {
        var raw = await _session.ExecuteWithResultAsync(GroupSystem, CmdGetFullStatus, null, cancellationToken).ConfigureAwait(false);
        if (raw.Length != _profile.StatusBufferSize)
        {
            throw new PentaxProtocolException(
                $"Expected a {_profile.StatusBufferSize}-byte status dump for {_profile.Name}, got {raw.Length}.");
        }

        return raw;
    }

    /// <summary>[00 04] Get Identity returns two 32-bit values; byte 0 == 0 signals big-endian camera data
    /// (pslr.c's ipslr_identify: "Check the camera endian, which affect ID").</summary>
    private static uint ParseIdentity(ReadOnlySpan<byte> idBytes) =>
        idBytes[0] == 0
            ? BinaryPrimitives.ReadUInt32BigEndian(idBytes)
            : BinaryPrimitives.ReadUInt32LittleEndian(idBytes);

    // ----------------------------------------------------------------------------------------------
    // Settings (M3) - ipslr_handle_command_x18 in pslr.c. `cmd9Wrap` brackets the write with
    // [00 09] DSPTaskWUReq(1)/(2). pslr.c writes aperture unwrapped; this port does not: confirmed on K200D
    // (fw 1.01, 30 Nov 2026) that an unwrapped [18 17] answers S1=0 and changes nothing (dial M and Av), while
    // the wrapped one applies - read back, and the EXIF of a frame taken in each mode said f/8.
    // ----------------------------------------------------------------------------------------------

    public Task<byte> SetShutterSpeedAsync(int nominator, int denominator, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingShutterSpeed, [(uint)nominator, (uint)denominator], cancellationToken);

    public Task<byte> SetApertureAsync(int nominator, int denominator, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingAperture, [(uint)nominator, (uint)denominator, 0], cancellationToken);

    public Task<byte> SetIsoAsync(uint value, uint autoMin, uint autoMax, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingIso, [value, autoMin, autoMax], cancellationToken);

    public Task<byte> SetDriveModeAsync(uint driveMode, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingDriveMode, [driveMode], cancellationToken);

    public Task<byte> SetAeMeteringModeAsync(uint meteringMode, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingAeMeteringMode, [meteringMode], cancellationToken);

    public Task<byte> SetFlashModeAsync(uint flashMode, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingFlashMode, [flashMode], cancellationToken);

    public Task<byte> SetAfModeAsync(uint afMode, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingAfMode, [afMode], cancellationToken);

    public Task<byte> SetWhiteBalanceModeAsync(uint whiteBalanceMode, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingWhiteBalanceMode, [whiteBalanceMode], cancellationToken);

    /// <summary>`[18 11]` fine white balance adjustment: magenta/green and blue/amber shift around the
    /// chosen <paramref name="whiteBalanceMode"/>.</summary>
    public Task<byte> SetWhiteBalanceAdjustmentAsync(uint whiteBalanceMode, uint tint, uint temperature, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingWhiteBalanceAdjustment, [whiteBalanceMode, tint, temperature], cancellationToken);

    /// <summary>`[18 18]` exposure compensation (EV).</summary>
    public Task<byte> SetExposureCompensationAsync(int nominator, int denominator, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingExposureCompensation, [(uint)nominator, (uint)denominator], cancellationToken);

    /// <summary>`[18 1A]` flash exposure compensation (EV).</summary>
    public Task<byte> SetFlashExposureCompensationAsync(int nominator, int denominator, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingFlashExposureCompensation, [(uint)nominator, (uint)denominator], cancellationToken);

    /// <summary>`[18 06]` how the AF point is chosen (auto-5/11, manual select, spot).</summary>
    public Task<byte> SetAfPointSelectAsync(uint afPointSelect, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingAfPointSelect, [afPointSelect], cancellationToken);

    /// <summary>`[18 07]` the specific AF point(s), as a bitmask (PSLR_AF_POINT_* flags from the protocol doc).</summary>
    public Task<byte> SetAfPointAsync(uint afPointMask, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingAfPoint, [afPointMask], cancellationToken);

    /// <summary>`[18 12]` JPEG vs RAW vs RAW+JPEG. Leading `1` argument matches pslr_set_image_format exactly.</summary>
    public Task<byte> SetImageFormatAsync(uint imageFormat, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingImageFormat, [1, imageFormat], cancellationToken);

    /// <summary>`[18 1F]` PEF vs DNG when <see cref="SetImageFormatAsync"/> selected RAW/RAW+JPEG.</summary>
    public Task<byte> SetRawFormatAsync(uint rawFormat, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingRawFormat, [1, rawFormat], cancellationToken);

    /// <summary>`[18 23]` sRGB vs AdobeRGB.</summary>
    public Task<byte> SetColorSpaceAsync(uint colorSpace, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingColorSpace, [colorSpace], cancellationToken);

    /// <summary>`[18 1B]` JPEG "Custom Image"/picture-tone preset. K200D supports up to Monochrome - see
    /// <see cref="PslrJpegImageTone"/>'s doc comment.</summary>
    public Task<byte> SetJpegImageToneAsync(uint imageTone, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingJpegImageTone, [imageTone], cancellationToken);

    // ---- JPEG quality, resolution and the four -4..+4 properties (research 2 Dec 2026, docs/testing/jpeg-settings-research-02dec2026.md) ----
    // Ported from pkTriggerCord's pslr_set_jpeg_stars / _resolution / _saturation / _sharpness / _contrast / _hue and checked on a K200D
    // (Diagnostics menus 17 and 20, 2 Dec 2026): quality and size are written inside [00 09] and read back (the size reaches the picture
    // through the download, see PentaxPslrCameraService.JpegDownloadResolution); saturation, sharpness, contrast and hue are answered OK, plain
    // or wrapped, and NOT applied. The app calls the quality and size setters (through ApplySettings); only Diagnostics menu 17 calls the other four.

    /// <summary>`[18 13]` JPEG quality as the camera's own number: for the K200D 0 = three stars, 1 = two, 2 = one, 3 = none
    /// (<c>3 - stars</c>). Arguments <c>(1, value, 0)</c>, inside the [00 09] wrap, as pslr_set_jpeg_stars sends them.</summary>
    public Task<byte> SetJpegQualityRawAsync(uint rawQuality, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingJpegStars, [1, rawQuality, 0], cancellationToken);

    /// <summary>`[18 14]` JPEG resolution as the index of the camera's table: for the K200D 0 = 10M, 1 = 6M, 2 = 2M.
    /// Arguments <c>(1, index, 0)</c>, inside the [00 09] wrap.</summary>
    public Task<byte> SetJpegResolutionIndexAsync(uint resolutionIndex, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: true, SettingJpegResolution, [1, resolutionIndex, 0], cancellationToken);

    /// <summary>`[18 20]` saturation as the camera's raw value (menu value + 4: 4 = 0 in the menu, range 0..8). Arguments
    /// <c>(0, value, 0)</c>; a plain write without the [00 09] wrap, as pkTriggerCord sends it, unless <paramref name="wrapInDspWakeUp"/>.
    /// The K200D answered OK to an unwrapped aperture write and ignored it (30 Nov 2026), so Diagnostics menu 17 tries the plain write
    /// first, reads the value back, and only then the wrapped one.</summary>
    public Task<byte> SetJpegSaturationRawAsync(uint rawValue, bool wrapInDspWakeUp = false, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: wrapInDspWakeUp, SettingJpegSaturation, [0, rawValue, 0], cancellationToken);

    /// <summary>`[18 21]` sharpness; same encoding as <see cref="SetJpegSaturationRawAsync"/>.</summary>
    public Task<byte> SetJpegSharpnessRawAsync(uint rawValue, bool wrapInDspWakeUp = false, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: wrapInDspWakeUp, SettingJpegSharpness, [0, rawValue, 0], cancellationToken);

    /// <summary>`[18 22]` contrast; same encoding as <see cref="SetJpegSaturationRawAsync"/>.</summary>
    public Task<byte> SetJpegContrastRawAsync(uint rawValue, bool wrapInDspWakeUp = false, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: wrapInDspWakeUp, SettingJpegContrast, [0, rawValue, 0], cancellationToken);

    /// <summary>`[18 25]` hue; same encoding as <see cref="SetJpegSaturationRawAsync"/>.</summary>
    public Task<byte> SetJpegHueRawAsync(uint rawValue, bool wrapInDspWakeUp = false, CancellationToken cancellationToken = default) =>
        SetX18Async(cmd9Wrap: wrapInDspWakeUp, SettingJpegHue, [0, rawValue, 0], cancellationToken);

    /// <summary>`[18 01]` exposure mode (P/Tv/Av/M/B/...). Applies the profile's exposure-mode-numbering
    /// conversion if required (see <see cref="ICameraProfile.NeedsExposureModeConversion"/> and
    /// <see cref="PslrGuiExposureMode"/>) - pslr.c: "most of the cameras require this exposure mode conversion step".</summary>
    public Task<byte> SetExposureModeAsync(PslrExposureMode mode, CancellationToken cancellationToken = default)
    {
        var wireValue = _profile.NeedsExposureModeConversion ? (uint)ConvertToGuiExposureMode(mode) : (uint)mode;
        return SetX18Async(cmd9Wrap: true, SettingExposureMode, [1, wireValue], cancellationToken);
    }

    /// <summary>Direct port of pslr.c's exposure_mode_conversion(): collapses the OffAuto variants into
    /// their base mode and remaps onto the compact GUI numbering.</summary>
    private static PslrGuiExposureMode ConvertToGuiExposureMode(PslrExposureMode mode) => mode switch
    {
        PslrExposureMode.Green => PslrGuiExposureMode.Green,
        PslrExposureMode.P => PslrGuiExposureMode.P,
        PslrExposureMode.Sv => PslrGuiExposureMode.Sv,
        PslrExposureMode.Tv => PslrGuiExposureMode.Tv,
        PslrExposureMode.Av or PslrExposureMode.AvOffAuto => PslrGuiExposureMode.Av,
        PslrExposureMode.TAv => PslrGuiExposureMode.TAv,
        PslrExposureMode.M or PslrExposureMode.MOffAuto => PslrGuiExposureMode.M,
        PslrExposureMode.B or PslrExposureMode.BOffAuto => PslrGuiExposureMode.B,
        PslrExposureMode.X => PslrGuiExposureMode.X,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown exposure mode - refusing to silently substitute Program.")
    };

    private async Task<byte> SetX18Async(bool cmd9Wrap, byte subcommand, uint[] arguments, CancellationToken cancellationToken)
    {
        if (!cmd9Wrap)
        {
            return await _session.ExecuteFireAndForgetAsync(GroupSettings, subcommand, arguments, cancellationToken).ConfigureAwait(false);
        }

        await _session.ExecuteFireAndForgetAsync(GroupSystem, CmdDspTaskWuReq, [1], cancellationToken).ConfigureAwait(false);
        try
        {
            return await _session.ExecuteFireAndForgetAsync(GroupSettings, subcommand, arguments, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Always send the DSPTaskWUReq(2) wake-close, even if the setting write above threw or the
            // caller's token was cancelled mid-wait - otherwise the camera is left with the DSP "woken" and
            // never put back to sleep (P1-15). Best effort, on its own short-lived token: by the time we get
            // here the original token may already be cancelled, and this is cleanup, not the main operation.
            using var cleanupCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                await _session.ExecuteFireAndForgetAsync(GroupSystem, CmdDspTaskWuReq, [2], cleanupCts.Token, throwOnError: false)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is PentaxProtocolException or PentaxTransportException or OperationCanceledException)
            {
                // Best effort - the transport may already be in a bad state (that's often why we're here).
            }
        }
    }

    // ----------------------------------------------------------------------------------------------
    // Action commands (group 0x10) - no [00 09] DSPTaskWUReq wrap, no result to read back.
    // ----------------------------------------------------------------------------------------------

    /// <summary>`[10 0D] Bulb(on)`. K200D is an <see cref="ICameraProfile.OldBulbMode"/> camera: the shutter
    /// stays open for as long as the caller keeps <paramref name="on"/> true, timed on the host side (call
    /// again with false to close it) - there is no camera-side exposure-length setting to port here.
    ///
    /// CONFIRMED HAZARD (2026-11-14, real K200D, mode dial on B): calling <see cref="PressShutterAsync"/>
    /// with a full press while in Bulb mode WITHOUT first calling this with <paramref name="on"/> = true
    /// wedges the camera hard enough that neither a normal power-off/on cycle nor replugging USB recovers
    /// it - only pulling the battery did. Never send a full press in Bulb mode without this call first, and
    /// always pair it with a matching <paramref name="on"/> = false in a finally/cleanup path (see
    /// PentaxK200D.Diagnostics's BulbTestAsync for the sequence this should follow, and do not re-run that
    /// tool's Phase 1 - the no-SetBulbAsync case - again; it's what produced the wedge).</summary>
    public Task SetBulbAsync(bool on, CancellationToken cancellationToken = default) =>
        _session.ExecuteFireAndForgetAsync(GroupAction, CmdBulb, [(uint)(on ? 1 : 0)], cancellationToken);

    /// <summary>`[10 07] Green Button` - resets exposure compensation/Tv/Av back to the camera's defaults,
    /// same as pressing the green button on the body.</summary>
    public Task PressGreenButtonAsync(CancellationToken cancellationToken = default) =>
        _session.ExecuteFireAndForgetAsync(GroupAction, CmdGreenButton, [], cancellationToken);

    /// <summary>`[10 06] AE Lock` / `[10 08] AE Unlock`.</summary>
    public Task SetAeLockAsync(bool locked, CancellationToken cancellationToken = default) =>
        _session.ExecuteFireAndForgetAsync(GroupAction, locked ? CmdAeLock : CmdAeUnlock, [], cancellationToken);

    /// <summary>`[10 11] Dust Removal` - triggers the sensor-shake dust removal mechanism.</summary>
    public Task PressDustRemovalAsync(CancellationToken cancellationToken = default) =>
        _session.ExecuteFireAndForgetAsync(GroupAction, CmdDustRemoval, [], cancellationToken);

    // ----------------------------------------------------------------------------------------------
    // Diagnostic reads - not part of the status dump, each its own result-returning command.
    // ----------------------------------------------------------------------------------------------

    /// <summary>`[01 01] Get Firmware Version`: 4 bytes, one per version component. Direct port of
    /// pslr.c's ipslr_get_dspinfo(): "%d.%02d.%02d.%02d", byte order per the camera's own endianness
    /// (big-endian cameras, K200D included, read buf[0..3] in order; little-endian ones reverse it).</summary>
    public async Task<string> GetFirmwareVersionAsync(CancellationToken cancellationToken = default)
    {
        var raw = await _session.ExecuteWithResultAsync(GroupSystemContinued, CmdGetFirmwareVersion, null, cancellationToken)
            .ConfigureAwait(false);
        if (raw.Length != 4)
        {
            throw new PentaxProtocolException($"Expected 4 bytes from Get Firmware Version, got {raw.Length}.");
        }

        var (b0, b1, b2, b3) = _profile.ByteOrder == PentaxByteOrder.BigEndian
            ? (raw[0], raw[1], raw[2], raw[3])
            : (raw[3], raw[2], raw[1], raw[0]);
        return $"{b0}.{b1:D2}.{b2:D2}.{b3:D2}";
    }

    /// <summary>`[20 06] Read DateTime`: six 32-bit fields (year, month, day, hour, minute, second). Returns
    /// null rather than throwing if the camera's clock is unset/invalid (e.g. a dead clock battery reporting
    /// month 0) - that's a camera-state fact to show the user, not a protocol error.</summary>
    public async Task<DateTime?> GetDateTimeAsync(CancellationToken cancellationToken = default)
    {
        var raw = await _session.ExecuteWithResultAsync(GroupSystemSettings, CmdReadDateTime, null, cancellationToken)
            .ConfigureAwait(false);
        if (raw.Length != 24)
        {
            throw new PentaxProtocolException($"Expected 24 bytes from Read DateTime, got {raw.Length}.");
        }

        var year = (int)ReadUInt32(raw, 0);
        var month = (int)ReadUInt32(raw, 4);
        var day = (int)ReadUInt32(raw, 8);
        var hour = (int)ReadUInt32(raw, 12);
        var minute = (int)ReadUInt32(raw, 16);
        var second = (int)ReadUInt32(raw, 20);

        try
        {
            return new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    // ----------------------------------------------------------------------------------------------
    // Shutter and buffers (M4) - ipslr_press_shutter / pslr_get_buffer_status / pslr_delete_buffer.
    // ----------------------------------------------------------------------------------------------

    /// <summary>Half-press (<paramref name="fullPress"/> = false, autofocus) or full press (take the shot).
    /// Callers that need a buffer-mask snapshot before the press (to tell which buffer the resulting image
    /// lands in - see <see cref="GetBufferStatusMaskAsync"/>) must take it themselves immediately before
    /// calling this with <paramref name="fullPress"/> = true; this method no longer takes one itself (it used
    /// to call Get Full Status here and discard the result, which bought nothing but an extra round-trip).</summary>
    public Task PressShutterAsync(bool fullPress, CancellationToken cancellationToken = default) =>
        PressShutterAsync(fullPress, TimeSpan.Zero, cancellationToken);

    /// <summary>Same command as <see cref="PressShutterAsync(bool, CancellationToken)"/>, but the wait for the
    /// camera's outcome is extended by <paramref name="expectedExposure"/> (audit 15 Nov 2026 F-01): if the
    /// body keeps S1 at "busy" for the length of a long exposure, the default ~25s outcome bound would give up
    /// on a 30s shot that is still legitimately in progress. Only the give-up point changes - the same command
    /// and the same 50ms poll cadence go over the wire. ⚠ Hardware-unverified: whether the K200D actually
    /// holds S1 busy during the exposure (rather than confirming the press immediately).</summary>
    public Task PressShutterAsync(bool fullPress, TimeSpan expectedExposure, CancellationToken cancellationToken) =>
        _session.ExecuteFireAndForgetAsync(
            GroupAction, CmdShutter, [(uint)(fullPress ? 2 : 1)], cancellationToken,
            maxOutcomePolls: PslrSession.OutcomePollsFor(expectedExposure));

    /// <summary>`[02 00] Get Buffer Status`: bit N set means buffer N holds an undownloaded image.</summary>
    public async Task<uint> GetBufferStatusMaskAsync(CancellationToken cancellationToken = default)
    {
        var raw = await _session.ExecuteWithResultAsync(GroupBuffer, CmdGetBufferStatus, null, cancellationToken).ConfigureAwait(false);
        if (raw.Length != 8)
        {
            throw new PentaxProtocolException($"Expected 8 bytes from Get Buffer Status, got {raw.Length}.");
        }

        return ReadUInt32(raw, 0);
    }

    /// <summary>`[02 03] Delete Buffer`. Only call this after the downloaded file has been durably saved.</summary>
    public async Task DeleteBufferAsync(int bufferNumber, CancellationToken cancellationToken = default)
    {
        if (bufferNumber is < 0 or > 9)
        {
            throw new ArgumentOutOfRangeException(nameof(bufferNumber), bufferNumber, "Buffer number must be 0-9.");
        }

        await _session.ExecuteFireAndForgetAsync(GroupBuffer, CmdDeleteBuffer, [(uint)bufferNumber], cancellationToken)
            .ConfigureAwait(false);
    }

    // ----------------------------------------------------------------------------------------------
    // Download (M5) - pslr_buffer_open + pslr_buffer_read + ipslr_download, flattened into one call.
    // ----------------------------------------------------------------------------------------------

    /// <summary>Downloads the full content of one image buffer. Mirrors pslr_get_buffer(): select the
    /// buffer, walk its segment-info chain to find where the data lives in the camera's memory, then read
    /// it back in 64KB blocks via the special `[06 00]/[06 02]` download pair.</summary>
    public async Task<byte[]> DownloadBufferAsync(
        int bufferNumber, PslrBufferType bufferType, int resolution, CancellationToken cancellationToken = default)
    {
        await SelectBufferAsync(bufferNumber, bufferType, resolution, cancellationToken).ConfigureAwait(false);
        var segments = await ReadAllSegmentsAsync(cancellationToken).ConfigureAwait(false);

        // Audit 29 Nov 2026 K10: lengths come from the camera. A desynced chain could ask for gigabytes, or an address could
        // overflow; refuse it as a protocol failure (the caller leaves the frame in the camera) instead of allocating or throwing
        // a raw OverflowException / OutOfMemoryException that the connection clean-up does not expect.
        var totalLength = 0L;
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || (long)segment.Address + segment.Length > uint.MaxValue)
            {
                throw new PentaxProtocolException($"Buffer segment at 0x{segment.Address:X} reports an impossible length of {segment.Length} bytes.");
            }

            totalLength += segment.Length;
        }

        if (totalLength > MaxImageBytes)
        {
            throw new PentaxProtocolException($"The camera reports an image of {totalLength} bytes, more than the {MaxImageBytes} this app accepts - refusing it.");
        }

        var buffer = new byte[totalLength];
        var position = 0;

        foreach (var segment in segments)
        {
            uint segmentPosition = 0;
            while (segmentPosition < segment.Length)
            {
                var blockSize = (int)Math.Min(DownloadBlockSize, segment.Length - segmentPosition);
                var block = await DownloadBlockAsync(checked(segment.Address + segmentPosition), (uint)blockSize, cancellationToken)
                    .ConfigureAwait(false);
                block.CopyTo(buffer.AsSpan(position, blockSize));
                position += blockSize;
                segmentPosition += (uint)blockSize;
            }
        }

        return buffer;
    }

    /// <summary>`[02 01] Select Buffer(buffer_number, buffer_type, buffer_resolution, 0)` - the 4-argument
    /// form for !old_scsi_command cameras (K200D included).</summary>
    private Task SelectBufferAsync(int bufferNumber, PslrBufferType bufferType, int resolution, CancellationToken cancellationToken) =>
        _session.ExecuteFireAndForgetAsync(
            GroupBuffer, CmdSelectBuffer,
            [(uint)bufferNumber, (uint)bufferType, (uint)resolution, 0],
            cancellationToken);

    /// <summary>Walks `[04 00]`/`[04 01]` Get/Next Segment Info until the "last block" marker (b==2),
    /// collecting the b==3 "data chunk" entries (addr+length) in order - direct port of pslr_buffer_open's
    /// segment-collection loop.</summary>
    private async Task<List<BufferSegment>> ReadAllSegmentsAsync(CancellationToken cancellationToken)
    {
        var segments = new List<BufferSegment>();
        var sawEnd = false;

        for (var i = 0; i < MaxSegmentBlocks; i++)
        {
            var (_, b, addr, length) = await ReadSegmentInfoAsync(cancellationToken).ConfigureAwait(false);
            if (b == 3)
            {
                segments.Add(new BufferSegment(addr, length));
            }

            await NextSegmentAsync(cancellationToken).ConfigureAwait(false);

            if (b == 2)
            {
                sawEnd = true;
                break;
            }
        }

        // Never hand back a partial image: if the chain didn't terminate within MaxSegmentBlocks entries, or
        // terminated with no data chunks at all, something is wrong (camera desync, unexpected protocol
        // variant) and the caller must not download/save/delete-from-camera whatever we did collect.
        if (!sawEnd)
        {
            throw new PentaxProtocolException(
                $"Buffer segment chain did not terminate after {MaxSegmentBlocks} entries; refusing a partial image.");
        }

        if (segments.Count == 0)
        {
            throw new PentaxProtocolException("Camera reported no data segments for the selected buffer.");
        }

        return segments;
    }

    /// <summary>`[04 00] Get Buffer Segment Information`: retries while b==0 (not ready yet), matching
    /// ipslr_buffer_segment_info's own retry loop (up to 20 attempts) rather than PslrSession's generic polling.</summary>
    private async Task<(uint A, uint B, uint Addr, uint Length)> ReadSegmentInfoAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaxSegmentInfoRetries; attempt++)
        {
            var raw = await _session.ExecuteWithResultAsync(GroupSegment, CmdGetSegmentInfo, null, cancellationToken)
                .ConfigureAwait(false);
            if (raw.Length != 16)
            {
                throw new PentaxProtocolException($"Expected 16 bytes from Get Buffer Segment Info, got {raw.Length}.");
            }

            var b = ReadUInt32(raw, 4);
            if (b != 0)
            {
                return (ReadUInt32(raw, 0), b, ReadUInt32(raw, 8), ReadUInt32(raw, 12));
            }
        }

        throw new PentaxProtocolException("Timed out waiting for buffer segment info (b stayed 0).");
    }

    /// <summary>`[04 01] Next Buffer Segment(0)`. pslr.c sleeps 100ms *before* polling the outcome here -
    /// "100 too short, 1000 not short enough for PEF" - so that delay is reproduced in the same place.</summary>
    private async Task NextSegmentAsync(CancellationToken cancellationToken)
    {
        await _session.SendArgumentsAsync([0], cancellationToken).ConfigureAwait(false);
        await _session.SendCommandAsync(GroupSegment, CmdNextSegment, 4, cancellationToken).ConfigureAwait(false);
        await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        await _session.WaitForCommandOutcomeAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>`[06 00] Prepare Download(address, block)` followed by the special `[06 02] Get Download
    /// Data` read - pslr.c's ipslr_download() sends this as a raw `0x24`-typed CDB read directly (not the
    /// usual 0x26/0x49 result dance), so it bypasses <see cref="PslrSession"/>'s normal sequencing here too.</summary>
    private async Task<byte[]> DownloadBlockAsync(uint address, uint length, CancellationToken cancellationToken)
    {
        await _session.SendArgumentsAsync([address, length], cancellationToken).ConfigureAwait(false);
        await _session.SendCommandAsync(GroupDownload, CmdPrepareDownload, 8, cancellationToken).ConfigureAwait(false);
        await _session.WaitForCommandOutcomeAsync(cancellationToken).ConfigureAwait(false);

        byte[] downloadCdb = [0xF0, 0x24, GroupDownload, 0x02, 0x00, 0x00, 0x00, 0x00];
        var data = await _transport.ScsiReadAsync(downloadCdb, (int)length, cancellationToken).ConfigureAwait(false);

        await _session.WaitForCommandOutcomeAsync(cancellationToken).ConfigureAwait(false);
        return data;
    }

    /// <summary>Reads a camera-reported 32-bit value using the connected camera's own byte order
    /// (buffer status / segment info are plain data words, not CDB framing - see pslr.c's
    /// pslr_get_buffer_status/ipslr_buffer_segment_info, which both switch on <c>model->is_little_endian</c>).</summary>
    private uint ReadUInt32(ReadOnlySpan<byte> buffer, int offset)
    {
        var slice = buffer.Slice(offset, 4);
        return _profile.ByteOrder == PentaxByteOrder.BigEndian
            ? BinaryPrimitives.ReadUInt32BigEndian(slice)
            : BinaryPrimitives.ReadUInt32LittleEndian(slice);
    }

    /// <summary>Best-effort cleanup for callers that drop a <see cref="PentaxCamera"/> without explicitly
    /// disconnecting first (an unhandled exception, a cancelled operation). Not a substitute for calling
    /// <see cref="DisconnectAsync"/> in the normal path: this only gets a few seconds before giving up, and a
    /// transport already in a bad state may simply fail the attempt - see <see cref="TryDisconnectAsync"/>.</summary>
    public async ValueTask DisposeAsync()
    {
        // A caller that already ran TryDisconnectAsync (the camera service's close) is not followed by a second attempt:
        // on a dead link that only added another 3 s under the camera lock (review 20 Nov 2026).
        if (!_disconnectAttempted)
        {
            using var cleanupCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await TryDisconnectAsync(cleanupCts.Token).ConfigureAwait(false);
        }

        await _transport.DisposeAsync().ConfigureAwait(false);
    }
}
