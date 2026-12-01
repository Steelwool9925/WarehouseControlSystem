namespace WarehouseControl.Tests.Support;

/// <summary>
/// A hand-rolled <see cref="TimeProvider"/> whose clock only moves when a test moves it. Used
/// so time-dependent behaviour (the simulation heartbeat's staleness window) is asserted at an
/// exact boundary instead of by sleeping for real seconds and hoping.
/// </summary>
/// <remarks>
/// Deliberately not <c>Microsoft.Extensions.TimeProvider.Testing</c>: the only member any test
/// here needs is <see cref="GetUtcNow"/>, and the API project has its own reasons to keep the
/// dependency list short.
/// </remarks>
public sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public FakeTimeProvider() : this(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
    {
    }

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
