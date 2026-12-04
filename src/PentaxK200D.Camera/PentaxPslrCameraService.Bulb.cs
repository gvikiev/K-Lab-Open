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

/// <summary>Bulb: the early end of the host-timed wait, the dial guard and the messages of a Bulb close that failed.</summary>
public sealed partial class PentaxPslrCameraService
{
    /// <summary>Signal for the Bulb exposure in flight, if any (roadmap A1 / 2.2). Set and cleared by
    /// <see cref="CaptureAsync"/> around its host-timed wait; read lock-free by <see cref="EndBulbExposureEarly"/>,
    /// which must work while the capture holds <see cref="_cameraLock"/>.</summary>
    private CancellationTokenSource? _bulbEarlyEnd;

    /// <summary>
    /// True when the body's raw status exposure mode is Bulb (9 or 12 in the K200D's status encoding - the same two
    /// values the pre-Bulb dial check has always used). One rule for both guards around the shutter press: a Bulb
    /// request needs the dial on B, and a non-Bulb request must refuse while it is on B (2026-11-14 wedge hazard).
    /// </summary>
    internal static bool ReportsBulbMode(uint rawExposureMode) => rawExposureMode is 9 or 12;

    /// <summary>Review 21 Nov 2026: the failure a Bulb shot reports when the camera's volume disappears mid-exposure.
    /// <see cref="CameraFailureClassifier"/> reads it as a lost link; the simulator uses the same text.</summary>
    internal const string BulbDeviceLostMessage =
        "Camera disconnected during the Bulb exposure: its USB drive disappeared (cable out, camera switched off or batteries flat).";

    private static readonly TimeSpan BulbPresencePollInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The host-timed Bulb wait (review 21 Nov 2026): waits <paramref name="duration"/>, checking
    /// <paramref name="devicePresent"/> every <paramref name="pollInterval"/>. Returns true when the time ran out, false once
    /// the check says the camera is gone twice in a row; an unknown answer (null) keeps waiting. Cancellation throws as before.
    /// </summary>
    internal static async Task<bool> WaitBulbAsync(
        TimeSpan duration, Func<bool?> devicePresent, TimeSpan pollInterval, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var missingInARow = 0;
        while (true)
        {
            var left = duration - clock.Elapsed;
            if (left <= TimeSpan.Zero)
            {
                return true;
            }

            await Task.Delay(left < pollInterval ? left : pollInterval, ct).ConfigureAwait(false);

            // Final review 21 Nov 2026: gone twice in a row - one stray reading must not cut a long exposure short.
            missingInARow = devicePresent() == false ? missingInARow + 1 : 0;
            if (missingInARow >= 2)
            {
                return false;
            }
        }
    }

    /// <inheritdoc />
    public bool EndBulbExposureEarly()
    {
        var earlyEnd = Volatile.Read(ref _bulbEarlyEnd);
        if (earlyEnd is null)
        {
            return false;
        }

        try
        {
            earlyEnd.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            // The exposure finished between the read and the cancel - nothing left to end.
            return false;
        }
    }

    /// <summary>Forum-features audit F3: no word "rejected" here - the classifier reads it as a refused setting.</summary>
    internal const string BulbCloseFailedMessage =
        "The camera did not confirm the Bulb close command - the shutter may still be open. Check the camera; if it does not "
        + "respond, switch it off or remove the battery for 10 seconds.";

    internal const string BulbCloseUnconfirmedWarning =
        "The frame was saved, but the camera did not confirm the Bulb close command - check that the shutter is closed.";
}
