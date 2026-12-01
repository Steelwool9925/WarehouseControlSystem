using WarehouseControl.Api.Services;
using WarehouseControl.Tests.Support;

namespace WarehouseControl.Tests.Services;

public class SimulationHeartbeatTests
{
    [Fact]
    public void IsFresh_NeverStamped_IsFalse()
    {
        var heartbeat = new SimulationHeartbeat(new FakeTimeProvider());

        // A process that has come up but whose simulation has not yet run a tick is alive but
        // not ready. Zero-initialised backing state must not read as "ticked at the epoch".
        Assert.False(heartbeat.IsFresh);
        Assert.Null(heartbeat.LastTick);
    }

    [Theory]
    // Just inside the window, and exactly on the boundary, are both still fresh; one tick past
    // it is not. The boundary itself is the case most likely to be got wrong, so it is explicit.
    [InlineData(0, true)]
    [InlineData(9, true)]
    [InlineData(10, true)]
    [InlineData(11, false)]
    [InlineData(600, false)]
    public void IsFresh_TracksTheStalenessWindowFromTheLastStamp(int secondsSinceTick, bool expected)
    {
        var clock = new FakeTimeProvider();
        var heartbeat = new SimulationHeartbeat(clock);

        heartbeat.Stamp();
        clock.Advance(TimeSpan.FromSeconds(secondsSinceTick));

        Assert.Equal(expected, heartbeat.IsFresh);
    }

    [Fact]
    public void Stamp_AfterGoingStale_RecoversFreshness()
    {
        var clock = new FakeTimeProvider();
        var heartbeat = new SimulationHeartbeat(clock);

        heartbeat.Stamp();
        clock.Advance(SimulationHeartbeat.StalenessThreshold + TimeSpan.FromSeconds(1));
        Assert.False(heartbeat.IsFresh);

        // A simulation that stalled and then resumed must drain and then return to rotation,
        // not latch unready until the process is restarted.
        heartbeat.Stamp();
        Assert.True(heartbeat.IsFresh);
    }

    [Fact]
    public void LastTick_ReportsTheStampedInstant()
    {
        var start = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var clock = new FakeTimeProvider(start);
        var heartbeat = new SimulationHeartbeat(clock);

        clock.Advance(TimeSpan.FromMinutes(2));
        heartbeat.Stamp();

        Assert.Equal(start.AddMinutes(2), heartbeat.LastTick);
    }
}
