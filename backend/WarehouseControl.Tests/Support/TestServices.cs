using Microsoft.Extensions.Logging.Abstractions;
using WarehouseControl.Api.Observability;
using WarehouseControl.Api.Services;
using WarehouseControl.Api.State;

namespace WarehouseControl.Tests.Support;

/// <summary>
/// Builds the simulation's services the way the container does, so the collaborators a test
/// does not care about — a logger, the metrics instruments — are supplied in one place instead
/// of at every <c>new</c> in the suite.
/// </summary>
/// <remarks>
/// Deliberately not a shared fixture: each factory call still returns a fresh graph over the
/// caller's own <see cref="WarehouseState"/>, because these tests assert on mutated state and
/// sharing it between them would couple their outcomes.
/// </remarks>
internal static class TestServices
{
    /// <summary>
    /// A dispatch service over <paramref name="state"/>. Pass <paramref name="metrics"/> when the
    /// test is asserting on instruments; otherwise it gets its own, which records into nothing.
    /// </summary>
    public static DispatchService Dispatch(WarehouseState state, WarehouseMetrics? metrics = null) =>
        new(state, metrics ?? new WarehouseMetrics(state), NullLogger<DispatchService>.Instance);

    /// <summary>
    /// A simulation service over <paramref name="state"/>, driven by calling
    /// <see cref="FleetSimulationService.Tick"/> directly rather than by starting its timer.
    /// </summary>
    public static FleetSimulationService Simulation(
        WarehouseState state,
        DispatchService dispatch,
        SimulationHeartbeat heartbeat,
        WarehouseMetrics? metrics = null) =>
        new(
            state,
            dispatch,
            heartbeat,
            metrics ?? new WarehouseMetrics(state),
            NullLogger<FleetSimulationService>.Instance);
}
