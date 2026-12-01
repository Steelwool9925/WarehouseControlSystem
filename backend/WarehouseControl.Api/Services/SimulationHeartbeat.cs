namespace WarehouseControl.Api.Services;

/// <summary>
/// Records when the simulation last advanced, so readiness can be a genuinely different
/// question from liveness: a process can be alive and serving HTTP while its simulation loop
/// has died, and in that state the API returns stale data and should be pulled out of rotation.
/// </summary>
/// <remarks>
/// Takes a <see cref="TimeProvider"/> rather than reading <c>DateTimeOffset.UtcNow</c> directly
/// so the staleness boundary is testable by moving a fake clock instead of sleeping.
/// </remarks>
public sealed class SimulationHeartbeat(TimeProvider timeProvider)
{
    /// <summary>
    /// How long the simulation may go without ticking before readiness fails. The tick interval
    /// is one second (see <see cref="FleetSimulationService"/>), so this tolerates a handful of
    /// missed ticks — enough that a GC pause or a loaded host does not flap the probe, short
    /// enough that a genuinely dead loop is caught within a readiness period or two.
    /// </summary>
    public static readonly TimeSpan StalenessThreshold = TimeSpan.FromSeconds(10);

    private long _lastTickTicks;
    private bool _everTicked;

    /// <summary>Called by the simulation at the end of every successful tick.</summary>
    public void Stamp()
    {
        Interlocked.Exchange(ref _lastTickTicks, timeProvider.GetUtcNow().UtcTicks);
        _everTicked = true;
    }

    /// <summary>
    /// The last recorded tick, or <see langword="null"/> if the simulation has not yet run one.
    /// </summary>
    public DateTimeOffset? LastTick => _everTicked
        ? new DateTimeOffset(Interlocked.Read(ref _lastTickTicks), TimeSpan.Zero)
        : null;

    /// <summary>
    /// True when the simulation has ticked at least once and did so recently enough. Both
    /// halves matter: a never-started loop and a stopped loop are both unready, and neither is
    /// distinguishable from the outside by whether the process answers HTTP.
    /// </summary>
    public bool IsFresh =>
        LastTick is { } lastTick &&
        timeProvider.GetUtcNow() - lastTick <= StalenessThreshold;
}
