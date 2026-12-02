using System.Diagnostics;

namespace WarehouseControl.Api.Observability;

/// <summary>
/// The activity source for spans the warehouse starts itself, as opposed to the ones the
/// framework's HTTP instrumentation creates around incoming requests.
/// </summary>
/// <remarks>
/// Static rather than injected because <see cref="ActivitySource"/> is the framework's own
/// ambient-context mechanism: a span started here attaches to whatever
/// <see cref="Activity.Current"/> already exists, so a span created inside a request handler
/// becomes a child of that request's span without anything being threaded through. When no
/// listener is subscribed, <see cref="ActivitySource.StartActivity(string, ActivityKind)"/>
/// returns <see langword="null"/> and costs nothing, which is why the call sites are
/// null-conditional rather than guarded by a configuration check.
/// </remarks>
public static class WarehouseTelemetry
{
    /// <summary>
    /// The name of both the activity source and the meter: one component, one identity, so a
    /// reader correlating a trace with a metric does not have to learn two names.
    /// </summary>
    public const string Name = "WarehouseControl.Warehouse";

    /// <summary>Span emitted when an order is accepted or refused.</summary>
    public const string CreateOrderActivity = "warehouse.create_order";

    /// <summary>Span emitted by a dispatch cycle that had pending work to place.</summary>
    public const string DispatchCycleActivity = "warehouse.dispatch_cycle";

    public static readonly ActivitySource Source = new(Name, "1.0.0");
}
