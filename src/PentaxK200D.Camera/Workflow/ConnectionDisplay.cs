namespace PentaxK200D.Camera.Workflow;

/// <summary>
/// FR v1.0 FR-CON-02 (21 Nov 2026): the states the status pill names, each with its own icon. A display projection of the
/// app's existing facts (has a status been read, did the last read answer, is an operation or a sequence running, was the
/// link declared lost) - it decides nothing and talks to no camera.
/// </summary>
public enum ConnectionDisplayState
{
    /// <summary>No status read yet and nothing running.</summary>
    Unknown,

    /// <summary>No status read yet, the first camera call is running.</summary>
    Connecting,

    Ready,

    /// <summary>A camera operation is running (a shot, Apply, Import, a refresh).</summary>
    Busy,

    /// <summary>An interval sequence owns the camera.</summary>
    Interval,

    /// <summary>The last read did not answer, but no operation was lost with it.</summary>
    NotResponding,

    /// <summary>The link was declared lost (a camera call failed on the transport); controls stay off until it answers.</summary>
    Lost
}

public static class ConnectionDisplay
{
    /// <summary>Lost wins over everything; then a running sequence, a running operation, the last answer.</summary>
    public static ConnectionDisplayState From(bool hasStatus, bool connected, bool busy, bool intervalRunning, bool connectionLost)
    {
        if (connectionLost)
        {
            return ConnectionDisplayState.Lost;
        }

        if (intervalRunning)
        {
            return ConnectionDisplayState.Interval;
        }

        if (!hasStatus)
        {
            return busy ? ConnectionDisplayState.Connecting : ConnectionDisplayState.Unknown;
        }

        if (busy)
        {
            return ConnectionDisplayState.Busy;
        }

        return connected ? ConnectionDisplayState.Ready : ConnectionDisplayState.NotResponding;
    }
}
