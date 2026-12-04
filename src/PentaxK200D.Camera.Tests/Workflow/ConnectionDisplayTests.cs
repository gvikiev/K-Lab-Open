using PentaxK200D.Camera.Workflow;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>FR v1.0 FR-CON-02 (21 Nov 2026): one named state for the status pill, each with its own icon.</summary>
public sealed class ConnectionDisplayTests
{
    [Theory]
    // hasStatus, connected, busy, interval, lost -> state
    [InlineData(false, false, false, false, false, ConnectionDisplayState.Unknown)]
    [InlineData(false, false, true, false, false, ConnectionDisplayState.Connecting)]
    [InlineData(true, true, false, false, false, ConnectionDisplayState.Ready)]
    [InlineData(true, true, true, false, false, ConnectionDisplayState.Busy)]
    [InlineData(true, true, true, true, false, ConnectionDisplayState.Interval)]
    [InlineData(true, false, false, false, false, ConnectionDisplayState.NotResponding)]
    [InlineData(true, false, false, false, true, ConnectionDisplayState.Lost)]
    [InlineData(true, true, true, true, true, ConnectionDisplayState.Lost)]
    public void Each_situation_has_one_state(bool hasStatus, bool connected, bool busy, bool interval, bool lost, ConnectionDisplayState expected) =>
        Assert.Equal(expected, ConnectionDisplay.From(hasStatus, connected, busy, interval, lost));
}
