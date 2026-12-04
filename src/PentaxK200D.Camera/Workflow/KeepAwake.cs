using System.Runtime.InteropServices;

namespace PentaxK200D.Camera.Workflow;

/// <summary>
/// Forum-features audit F2 (28 Nov 2026): Windows must not go to sleep on its own while the camera works - the host
/// times a Bulb exposure and runs an interval, so a sleeping PC leaves the shutter open and the sequence stopped.
/// The display may still turn off. It does not stop a sleep the user asks for (Start menu, lid, power button).
/// <para>The Windows request belongs to the calling thread: call <see cref="Set"/> from one thread only (the app's
/// UI thread).</para>
/// </summary>
public sealed partial class KeepAwake
{
    private const uint Continuous = 0x80000000;
    private const uint SystemRequired = 0x00000001;

    private readonly Action<bool> _apply;
    private bool _held;

    /// <param name="apply">Test seam; production asks Windows.</param>
    public KeepAwake(Action<bool>? apply = null) => _apply = apply ?? ApplyToWindows;

    public void Set(bool needed)
    {
        if (needed == _held)
        {
            return;
        }

        _held = needed;
        _apply(needed);
    }

    private static void ApplyToWindows(bool needed) =>
        _ = SetThreadExecutionState(needed ? Continuous | SystemRequired : Continuous);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
