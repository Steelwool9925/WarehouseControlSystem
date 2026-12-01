using WarehouseControl.Api.Services;
using WarehouseControl.Api.State;

namespace WarehouseControl.Api.Endpoints;

/// <summary>
/// Liveness and readiness probes. These are deliberately two different questions rather than
/// two routes onto the same answer, because an orchestrator does two different things with
/// them: a failing liveness probe restarts the container, a failing readiness probe only takes
/// it out of the load-balancer rotation. Aliasing them would mean a stalled simulation gets the
/// process killed instead of quietly drained, and a cold start gets killed instead of waited on.
/// </summary>
public static class HealthEndpoints
{
    /// <summary>The liveness route, shared with everything that has to call or exclude it.</summary>
    public const string LivenessRoute = "/healthz";

    /// <summary>The readiness route.</summary>
    public const string ReadinessRoute = "/readyz";

    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        // Liveness: the process is running and the HTTP pipeline can answer. Nothing more — any
        // dependency check here would turn a transient downstream problem into a restart loop.
        app.MapGet(LivenessRoute, () => Results.Ok(new { status = "healthy" }))
            .WithName("Liveness")
            .ExcludeFromDescription();

        // Readiness: this instance can serve *correct* answers. That needs the in-memory state
        // seeded and the simulation actually advancing, since the API would otherwise serve a
        // frozen snapshot of the warehouse with a cheerful 200.
        app.MapGet(ReadinessRoute, (WarehouseState state, SimulationHeartbeat heartbeat) =>
        {
            var seeded = !state.Robots.IsEmpty && !state.Inventory.IsEmpty;
            var simulationFresh = heartbeat.IsFresh;

            var payload = new
            {
                status = seeded && simulationFresh ? "ready" : "not-ready",
                seeded,
                simulationFresh,
                lastTick = heartbeat.LastTick,
            };

            return seeded && simulationFresh
                ? Results.Ok(payload)
                : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
        })
            .WithName("Readiness")
            .ExcludeFromDescription();

        return app;
    }
}
