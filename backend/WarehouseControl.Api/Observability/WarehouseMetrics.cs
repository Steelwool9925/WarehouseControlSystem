using System.Diagnostics.Metrics;
using WarehouseControl.Api.Domain;
using WarehouseControl.Api.State;

namespace WarehouseControl.Api.Observability;

/// <summary>
/// Every domain instrument the warehouse publishes, owned by one <see cref="Meter"/> so there is
/// a single place to read what this service measures and a single name for an exporter to
/// subscribe to.
/// </summary>
/// <remarks>
/// <para>
/// Instruments come from <c>System.Diagnostics.Metrics</c>, which is part of the framework — the
/// OpenTelemetry packages only <em>export</em> what is recorded here, so the domain code has no
/// compile-time dependency on a telemetry vendor and the instruments still work (for
/// <c>dotnet-counters</c>, or for a test's <see cref="MeterListener"/>) when no exporter is
/// configured at all.
/// </para>
/// <para>
/// Counters and the histogram are recorded at the moment the thing happens; the
/// <see cref="Meter.CreateObservableGauge{T}(string, Func{IEnumerable{Measurement{T}}}, string?, string?)"/>
/// instruments are pulled from <see cref="WarehouseState"/> on each collection cycle, because a
/// fleet's composition is a level rather than an event — pushing it on change would make the
/// current value depend on having seen every prior delta.
/// </para>
/// <para>
/// Dashboards query the Prometheus rendering of these names, which the OTLP/Prometheus
/// translation derives mechanically: dots become underscores, a counter gains <c>_total</c>, and
/// a unit that is not an annotation gains a suffix. So the instruments below arrive as
/// <c>warehouse_orders_created_total</c>, <c>warehouse_orders_rejected_total</c>,
/// <c>warehouse_dispatch_assignments_total</c>,
/// <c>warehouse_dispatch_unassignable_tasks_total</c>,
/// <c>warehouse_simulation_ticks_total</c>, <c>warehouse_pick_duration_seconds</c>,
/// <c>warehouse_robots_count</c>, <c>warehouse_robots_battery_percent</c>,
/// <c>warehouse_orders_count</c> and <c>warehouse_tasks_count</c>. Renaming an instrument here
/// silently empties a panel there, so the names are covered by tests.
/// </para>
/// </remarks>
public sealed class WarehouseMetrics : IDisposable
{
    /// <summary>
    /// The meter name an exporter subscribes to (<c>AddMeter</c>). Shared with the activity
    /// source name in <see cref="WarehouseTelemetry"/>: traces and metrics from this service
    /// describe the same component, so they identify themselves the same way.
    /// </summary>
    public const string MeterName = WarehouseTelemetry.Name;

    /// <summary>Dimension carrying a domain status value: robot, order or pick task.</summary>
    public const string StatusTag = "status";

    /// <summary>Dimension carrying a robot's display name. Four robots, so bounded.</summary>
    public const string RobotTag = "robot";

    /// <summary>Dimension carrying why an order was refused.</summary>
    public const string ReasonTag = "reason";

    /// <summary>An order arrived with no line items at all.</summary>
    public const string ReasonNoSkus = "no_skus";

    /// <summary>An order carried a null or whitespace SKU.</summary>
    public const string ReasonBlankSku = "blank_sku";

    /// <summary>An order named a SKU that is not in the inventory catalogue.</summary>
    public const string ReasonUnknownSku = "unknown_sku";

    private const string MeterVersion = "1.0.0";

    private readonly WarehouseState _state;
    private readonly Meter _meter;
    private readonly Counter<long> _ordersCreated;
    private readonly Counter<long> _ordersRejected;
    private readonly Counter<long> _dispatchAssignments;
    private readonly Counter<long> _unassignableTasks;
    private readonly Counter<long> _simulationTicks;
    private readonly Histogram<double> _pickDuration;

    public WarehouseMetrics(WarehouseState state)
    {
        _state = state;

        // Scope is set to this instance so a listener can subscribe to exactly these instruments.
        // Without it, two WarehouseMetrics instances live in one process (as they are when xUnit
        // runs test classes in parallel) are indistinguishable by meter name, and one test's
        // listener would see another test's measurements.
        _meter = new Meter(new MeterOptions(MeterName)
        {
            Version = MeterVersion,
            Scope = this,
        });

        _ordersCreated = _meter.CreateCounter<long>(
            "warehouse.orders.created",
            unit: "{order}",
            description: "Orders accepted into the warehouse.");

        _ordersRejected = _meter.CreateCounter<long>(
            "warehouse.orders.rejected",
            unit: "{order}",
            description: "Orders refused at validation, by reason.");

        _dispatchAssignments = _meter.CreateCounter<long>(
            "warehouse.dispatch.assignments",
            unit: "{assignment}",
            description: "Pick tasks assigned to a robot, by robot.");

        // The interesting failure mode: work is waiting and the fleet cannot take it, because
        // every robot is busy or below the low-battery threshold. Without this instrument that
        // state is invisible — pending tasks simply sit there and no counter moves.
        _unassignableTasks = _meter.CreateCounter<long>(
            "warehouse.dispatch.unassignable_tasks",
            unit: "{task}",
            description: "Pending pick tasks a dispatch cycle could not place on any robot.");

        _simulationTicks = _meter.CreateCounter<long>(
            "warehouse.simulation.ticks",
            unit: "{tick}",
            description: "Completed simulation ticks. The rate should hold at one per second.");

        // Bucket boundaries are chosen against the simulation's own geometry rather than the
        // SDK's default (web-latency) ladder: one grid cell per one-second tick across a 10x10
        // grid puts almost every pick between 1 and 18 seconds, which the default boundaries
        // would compress into a single bucket.
        _pickDuration = _meter.CreateHistogram<double>(
            "warehouse.pick.duration",
            unit: "s",
            description: "Time from assigning a pick task to completing it.",
            advice: new InstrumentAdvice<double>
            {
                HistogramBucketBoundaries = [1, 2, 3, 5, 8, 12, 18, 30],
            });

        _meter.CreateObservableGauge(
            "warehouse.robots.count",
            ObserveRobotsByStatus,
            unit: "{robot}",
            description: "Robots in the fleet, by status.");

        _meter.CreateObservableGauge(
            "warehouse.robots.battery.percent",
            ObserveRobotBattery,
            unit: "%",
            description: "Remaining charge of each robot.");

        _meter.CreateObservableGauge(
            "warehouse.orders.count",
            ObserveOrdersByStatus,
            unit: "{order}",
            description: "Orders known to the warehouse, by status.");

        _meter.CreateObservableGauge(
            "warehouse.tasks.count",
            ObserveTasksByStatus,
            unit: "{task}",
            description: "Pick tasks known to the warehouse, by status.");
    }

    /// <summary>Records an order that passed validation and became pick tasks.</summary>
    public void RecordOrderCreated() => _ordersCreated.Add(1);

    /// <summary>
    /// Records an order refused at validation. <paramref name="reason"/> is one of the
    /// <c>Reason*</c> constants on this class — a closed set, so the dimension stays bounded
    /// even though the rejected values themselves (SKU strings) are caller-controlled.
    /// </summary>
    public void RecordOrderRejected(string reason) =>
        _ordersRejected.Add(1, new KeyValuePair<string, object?>(ReasonTag, reason));

    /// <summary>Records one pick task placed on <paramref name="robotName"/>.</summary>
    public void RecordAssignment(string robotName) =>
        _dispatchAssignments.Add(1, new KeyValuePair<string, object?>(RobotTag, robotName));

    /// <summary>Records one pending task a dispatch cycle could not place.</summary>
    public void RecordUnassignableTask() => _unassignableTasks.Add(1);

    /// <summary>Records one completed simulation tick.</summary>
    public void RecordTick() => _simulationTicks.Add(1);

    /// <summary>
    /// Records how long a pick took, measured from assignment to completion — the same interval
    /// the dashboard's average-pick-time KPI reports, so the two never disagree.
    /// </summary>
    public void RecordPickDuration(TimeSpan duration) =>
        _pickDuration.Record(duration.TotalSeconds);

    public void Dispose() => _meter.Dispose();

    private IEnumerable<Measurement<int>> ObserveRobotsByStatus() =>
        CountByStatus(_state.Robots.Values, static robot => robot.Status);

    private IEnumerable<Measurement<int>> ObserveOrdersByStatus() =>
        CountByStatus(_state.Orders.Values, static order => order.Status);

    private IEnumerable<Measurement<int>> ObserveTasksByStatus() =>
        CountByStatus(_state.Tasks.Values, static task => task.Status);

    private IEnumerable<Measurement<double>> ObserveRobotBattery()
    {
        foreach (var robot in _state.Robots.Values)
        {
            yield return new Measurement<double>(
                robot.BatteryPercent,
                new KeyValuePair<string, object?>(RobotTag, robot.Name));
        }
    }

    /// <summary>
    /// Counts <paramref name="items"/> by status, reporting every member of
    /// <typeparamref name="TStatus"/> including the ones nothing is currently in. Emitting the
    /// zeroes matters: a series that simply stops being reported leaves a gap in a graph, and a
    /// gap is how a broken pipeline looks — an empty charging bay should read as a flat zero.
    /// </summary>
    private static List<Measurement<int>> CountByStatus<TItem, TStatus>(
        IEnumerable<TItem> items,
        Func<TItem, TStatus> statusOf)
        where TStatus : struct, Enum
    {
        var counts = new Dictionary<TStatus, int>();
        foreach (var status in Enum.GetValues<TStatus>())
        {
            counts[status] = 0;
        }

        foreach (var item in items)
        {
            var status = statusOf(item);
            counts[status] = counts.TryGetValue(status, out var count) ? count + 1 : 1;
        }

        var measurements = new List<Measurement<int>>(counts.Count);
        foreach (var (status, count) in counts)
        {
            measurements.Add(new Measurement<int>(
                count,
                new KeyValuePair<string, object?>(StatusTag, status.ToString())));
        }

        return measurements;
    }
}
