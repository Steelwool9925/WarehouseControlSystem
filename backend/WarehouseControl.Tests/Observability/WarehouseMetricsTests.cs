using System.Diagnostics.Metrics;
using WarehouseControl.Api.Domain;
using WarehouseControl.Api.Observability;
using WarehouseControl.Api.Services;
using WarehouseControl.Api.State;
using WarehouseControl.Tests.Support;

namespace WarehouseControl.Tests.Observability;

/// <summary>
/// Asserts that every instrument actually emits when the domain event it describes happens, and
/// that it emits under the name and dimension the dashboards query.
/// </summary>
/// <remarks>
/// <para>
/// The names are spelled out as literals on purpose. A renamed instrument is a silently empty
/// Grafana panel — indistinguishable, to a reader, from a broken collector — so the name is
/// treated as a published contract and these tests are what break when it changes.
/// </para>
/// <para>
/// Everything here goes through <see cref="MeterListener"/>, the framework's own in-process
/// subscriber. No exporter, no collector, no network: the question these tests answer is whether
/// the application records what it claims to, which is upstream of anywhere the telemetry is
/// shipped to.
/// </para>
/// </remarks>
public class WarehouseMetricsTests
{
    [Fact]
    public void Instruments_RecordTheWholeLifeOfAnOrder_FromAcceptanceToCompletedPick()
    {
        var state = SingleRobotWarehouse(batteryPercent: 100);
        using var metrics = new WarehouseMetrics(state);
        using var collector = new MetricCollector(metrics);
        var dispatch = TestServices.Dispatch(state, metrics);
        var simulation = TestServices.Simulation(
            state, dispatch, new SimulationHeartbeat(new FakeTimeProvider()), metrics);

        Assert.True(dispatch.CreateOrder("cust-1", ["SKU-X"]).IsSuccess);

        // Tick 1 assigns the task and steps the robot; tick 2 arrives and completes the pick.
        simulation.Tick();
        simulation.Tick();

        Assert.Equal(1, collector.Total("warehouse.orders.created"));
        Assert.Equal(0, collector.Total("warehouse.orders.rejected"));
        Assert.Equal(2, collector.Total("warehouse.simulation.ticks"));

        // The assignment is attributed to the robot that took it, which is what lets a dashboard
        // show work distribution across the fleet rather than one undifferentiated rate.
        var assignmentsByRobot = collector.SumByTag(
            "warehouse.dispatch.assignments", WarehouseMetrics.RobotTag);
        var attributed = Assert.Single(assignmentsByRobot);
        Assert.Equal("R1", attributed.Key);
        Assert.Equal(1, attributed.Value);

        // Every pending task found a robot, so nothing was counted as unplaceable.
        Assert.Equal(0, collector.Total("warehouse.dispatch.unassignable_tasks"));

        // One completed pick, one histogram record. The clock here is the real one (the task's
        // own timestamps), so the assertion is on the fact of the measurement and its sign, not
        // on a duration a test cannot control.
        var pickDuration = Assert.Single(collector.Values("warehouse.pick.duration"));
        Assert.InRange(pickDuration, 0, 60);
    }

    [Fact]
    public void UnassignableTasks_AreCountedWhenTheFleetCannotTakeTheWork()
    {
        // One robot, too flat to be dispatched: the task stays Pending and no assignment
        // happens, which from outside is indistinguishable from an idle warehouse unless this
        // counter moves.
        var state = SingleRobotWarehouse(batteryPercent: DispatchService.LowBatteryThreshold - 5);
        using var metrics = new WarehouseMetrics(state);
        using var collector = new MetricCollector(metrics);
        var dispatch = TestServices.Dispatch(state, metrics);

        Assert.True(dispatch.CreateOrder("cust-1", ["SKU-X"]).IsSuccess);
        dispatch.RunDispatchCycle();
        dispatch.RunDispatchCycle();

        // Once per cycle per task still waiting — the signal is a rate, so a warehouse that
        // stays stuck keeps reporting it rather than reporting it once and going quiet.
        Assert.Equal(2, collector.Total("warehouse.dispatch.unassignable_tasks"));
        Assert.Equal(0, collector.Total("warehouse.dispatch.assignments"));
        Assert.Equal(PickTaskStatus.Pending, Assert.Single(state.Tasks.Values).Status);
    }

    [Fact]
    public void OrdersRejected_CountsEachValidationFailure_UnderItsOwnReason()
    {
        var state = SingleRobotWarehouse(batteryPercent: 100);
        using var metrics = new WarehouseMetrics(state);
        using var collector = new MetricCollector(metrics);
        var dispatch = TestServices.Dispatch(state, metrics);

        Assert.False(dispatch.CreateOrder("cust-1", null).IsSuccess);
        Assert.False(dispatch.CreateOrder("cust-1", []).IsSuccess);
        Assert.False(dispatch.CreateOrder("cust-1", [" "]).IsSuccess);
        Assert.False(dispatch.CreateOrder("cust-1", ["NOT-A-SKU"]).IsSuccess);

        var byReason = collector.SumByTag(
            "warehouse.orders.rejected", WarehouseMetrics.ReasonTag);

        // A null list and an empty one are the same rejection: no line items.
        Assert.Equal(2, byReason[WarehouseMetrics.ReasonNoSkus]);
        Assert.Equal(1, byReason[WarehouseMetrics.ReasonBlankSku]);
        Assert.Equal(1, byReason[WarehouseMetrics.ReasonUnknownSku]);
        Assert.Equal(3, byReason.Count);

        // The reason is the dimension; the SKU the client sent is not. A rejected order carries
        // caller-controlled strings, and putting those on a metric would let a client with a
        // typo generator blow up the time-series cardinality.
        Assert.Equal(0, collector.Total("warehouse.orders.created"));
    }

    [Fact]
    public void ObservableGauges_ReportEveryStatus_AndTrackStateAsItChanges()
    {
        var state = new WarehouseState();
        state.Seed();
        using var metrics = new WarehouseMetrics(state);
        using var collector = new MetricCollector(metrics);
        var dispatch = TestServices.Dispatch(state, metrics);

        collector.ReadObservables();

        // All four robot statuses are reported even though three of them are empty. The zeroes
        // are the point: a series that stops being reported leaves a gap in a graph, and a gap
        // reads as a dead pipeline rather than as an empty charging bay.
        var seededRobots = collector.LatestByTag(
            "warehouse.robots.count", WarehouseMetrics.StatusTag);
        Assert.Equal(4, seededRobots[nameof(RobotStatus.Idle)]);
        Assert.Equal(0, seededRobots[nameof(RobotStatus.MovingToPick)]);
        Assert.Equal(0, seededRobots[nameof(RobotStatus.ReturningToStation)]);
        Assert.Equal(0, seededRobots[nameof(RobotStatus.Charging)]);
        Assert.Equal(4, seededRobots.Count);

        var seededOrders = collector.LatestByTag(
            "warehouse.orders.count", WarehouseMetrics.StatusTag);
        Assert.Equal(0, seededOrders[nameof(OrderStatus.Pending)]);
        Assert.Equal(0, seededOrders[nameof(OrderStatus.InProgress)]);
        Assert.Equal(0, seededOrders[nameof(OrderStatus.Fulfilled)]);
        Assert.Equal(3, seededOrders.Count);

        var seededTasks = collector.LatestByTag(
            "warehouse.tasks.count", WarehouseMetrics.StatusTag);
        Assert.Equal(0, seededTasks[nameof(PickTaskStatus.Pending)]);
        Assert.Equal(0, seededTasks[nameof(PickTaskStatus.Assigned)]);
        Assert.Equal(0, seededTasks[nameof(PickTaskStatus.Completed)]);
        Assert.Equal(3, seededTasks.Count);

        // One series per robot, keyed by the name an operator sees in the control room.
        var battery = collector.LatestByTag(
            "warehouse.robots.battery.percent", WarehouseMetrics.RobotTag);
        Assert.Equal(
            new[] { "Atlas", "Bolt", "Cog", "Dash" },
            battery.Keys.Order().ToArray());
        Assert.All(battery.Values, percent => Assert.Equal(100, percent));

        // Now move the warehouse and read again: a gauge reports the level at collection time,
        // so the second read has to disagree with the first.
        var firstSku = state.Inventory.Keys.Order().First();
        Assert.True(dispatch.CreateOrder("cust-1", [firstSku]).IsSuccess);
        dispatch.RunDispatchCycle();
        collector.ReadObservables();

        var robots = collector.LatestByTag("warehouse.robots.count", WarehouseMetrics.StatusTag);
        Assert.Equal(3, robots[nameof(RobotStatus.Idle)]);
        Assert.Equal(1, robots[nameof(RobotStatus.MovingToPick)]);

        var orders = collector.LatestByTag("warehouse.orders.count", WarehouseMetrics.StatusTag);
        Assert.Equal(0, orders[nameof(OrderStatus.Pending)]);
        Assert.Equal(1, orders[nameof(OrderStatus.InProgress)]);

        var tasks = collector.LatestByTag("warehouse.tasks.count", WarehouseMetrics.StatusTag);
        Assert.Equal(0, tasks[nameof(PickTaskStatus.Pending)]);
        Assert.Equal(1, tasks[nameof(PickTaskStatus.Assigned)]);
    }

    [Fact]
    public void Instruments_AreNotVisibleToAListenerWatchingADifferentInstance()
    {
        // The isolation the Scope on the meter buys. Without it, two WarehouseMetrics instances
        // in one process — which is what xUnit's parallel test classes produce — would be
        // indistinguishable by meter name, and the assertions above would see each other's
        // measurements.
        var state = SingleRobotWarehouse(batteryPercent: 100);
        using var observed = new WarehouseMetrics(state);
        using var other = new WarehouseMetrics(state);
        using var collector = new MetricCollector(observed);

        other.RecordTick();

        Assert.Equal(0, collector.Total("warehouse.simulation.ticks"));

        observed.RecordTick();

        Assert.Equal(1, collector.Total("warehouse.simulation.ticks"));
    }

    /// <summary>
    /// A deliberately minimal warehouse: one robot at the origin, one SKU two cells away, so an
    /// order produces exactly one task and the assignment and pick counts are exact rather than
    /// "at least".
    /// </summary>
    private static WarehouseState SingleRobotWarehouse(double batteryPercent)
    {
        var state = new WarehouseState();
        var robot = new Robot
        {
            Id = Guid.NewGuid(),
            Name = "R1",
            HomeStation = new GridPosition(0, 0),
            Position = new GridPosition(0, 0),
            BatteryPercent = batteryPercent,
        };
        state.Robots[robot.Id] = robot;
        state.Inventory["SKU-X"] = new InventoryLocation
        {
            Sku = "SKU-X",
            Description = "Test widget",
            Position = new GridPosition(2, 0),
            Quantity = 5,
        };

        return state;
    }

    /// <summary>
    /// Subscribes to exactly one <see cref="WarehouseMetrics"/> instance's instruments and keeps
    /// every measurement, so a test can assert on values and dimensions after the fact.
    /// </summary>
    private sealed class MetricCollector : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly List<Recorded> _recorded = [];
        private readonly Lock _gate = new();
        private readonly object _scope;

        public MetricCollector(WarehouseMetrics metrics)
        {
            _scope = metrics;

            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (ReferenceEquals(instrument.Meter.Scope, _scope))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };

            // One callback per numeric type the instruments use: long counters, int gauges,
            // double gauges and the duration histogram.
            _listener.SetMeasurementEventCallback<long>(Record);
            _listener.SetMeasurementEventCallback<int>(Record);
            _listener.SetMeasurementEventCallback<double>(Record);
            _listener.Start();
        }

        /// <summary>
        /// Pulls the observable gauges. They are only measured when something asks, so a test
        /// has to ask — in production the exporter's collection cycle does this.
        /// </summary>
        public void ReadObservables() => _listener.RecordObservableInstruments();

        public double Total(string instrumentName)
        {
            lock (_gate)
            {
                var total = 0.0;
                foreach (var measurement in _recorded)
                {
                    if (measurement.Name == instrumentName)
                    {
                        total += measurement.Value;
                    }
                }

                return total;
            }
        }

        public List<double> Values(string instrumentName)
        {
            lock (_gate)
            {
                var values = new List<double>();
                foreach (var measurement in _recorded)
                {
                    if (measurement.Name == instrumentName)
                    {
                        values.Add(measurement.Value);
                    }
                }

                return values;
            }
        }

        /// <summary>Sums every measurement by the value of one tag — for counters.</summary>
        public Dictionary<string, double> SumByTag(string instrumentName, string tagKey) =>
            Fold(instrumentName, tagKey, static (running, value) => running + value);

        /// <summary>
        /// Keeps the most recent measurement per tag value — for gauges, where an earlier
        /// collection cycle's number is history rather than something to add on to.
        /// </summary>
        public Dictionary<string, double> LatestByTag(string instrumentName, string tagKey) =>
            Fold(instrumentName, tagKey, static (_, value) => value);

        public void Dispose() => _listener.Dispose();

        private Dictionary<string, double> Fold(
            string instrumentName,
            string tagKey,
            Func<double, double, double> combine)
        {
            lock (_gate)
            {
                var folded = new Dictionary<string, double>();
                foreach (var measurement in _recorded)
                {
                    if (measurement.Name != instrumentName ||
                        !measurement.Tags.TryGetValue(tagKey, out var tagValue) ||
                        tagValue is null)
                    {
                        continue;
                    }

                    var key = tagValue.ToString()!;
                    folded[key] = folded.TryGetValue(key, out var running)
                        ? combine(running, measurement.Value)
                        : combine(0, measurement.Value);
                }

                return folded;
            }
        }

        private void Record<T>(
            Instrument instrument,
            T measurement,
            ReadOnlySpan<KeyValuePair<string, object?>> tags,
            object? state)
            where T : struct
        {
            var captured = new Dictionary<string, object?>(tags.Length);
            foreach (var tag in tags)
            {
                captured[tag.Key] = tag.Value;
            }

            lock (_gate)
            {
                _recorded.Add(new Recorded(
                    instrument.Name,
                    Convert.ToDouble(measurement),
                    captured));
            }
        }

        private sealed record Recorded(
            string Name,
            double Value,
            Dictionary<string, object?> Tags);
    }
}
