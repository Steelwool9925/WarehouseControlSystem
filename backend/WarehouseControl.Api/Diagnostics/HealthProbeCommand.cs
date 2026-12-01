using WarehouseControl.Api.Endpoints;

namespace WarehouseControl.Api.Diagnostics;

/// <summary>
/// A self-probe mode of this same executable, selected with <c>--healthcheck</c>.
/// </summary>
/// <remarks>
/// <para>
/// The runtime image is a chiselled base: it has no shell, no package manager and no HTTP
/// client. That is the point of it — there is nothing for an attacker who gets code execution
/// to pick up. Adding <c>curl</c> or a BusyBox binary purely so Docker can run a
/// <c>HEALTHCHECK</c> would hand that back, and a shell is exactly what the base image was
/// chosen to exclude.
/// </para>
/// <para>
/// So the probe is the application itself. <c>HEALTHCHECK</c> re-invokes the entrypoint with
/// <c>--healthcheck</c>; this runs, makes one request against the liveness route, and exits
/// 0 or 1. No extra binary, no shell, nothing in the image that was not already there.
/// </para>
/// <para>
/// Kubernetes never uses this path — the kubelet speaks HTTP to the probe routes directly, so
/// the Helm chart configures <c>httpGet</c> probes and this code is not involved. It exists for
/// Docker and Compose, which can only express a health check as a command inside the container.
/// </para>
/// </remarks>
public static class HealthProbeCommand
{
    public const string Flag = "--healthcheck";

    /// <summary>
    /// Matches the Docker <c>HEALTHCHECK --timeout</c>, less a margin, so this process exits
    /// with a real answer rather than being killed mid-request and reported as a generic
    /// failure.
    /// </summary>
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);

    public static bool IsRequestedBy(string[] args) => args.Contains(Flag);

    /// <summary>
    /// Probes the liveness route on the port this container serves and returns a process exit
    /// code: 0 healthy, 1 anything else.
    /// </summary>
    /// <remarks>
    /// Liveness, not readiness, is deliberate. Docker restarts an unhealthy container, which is
    /// the liveness response; readiness means "do not send traffic yet" and Compose has no way
    /// to act on it. A cold start or a briefly stalled simulation must not loop the container.
    /// </remarks>
    public static async Task<int> RunAsync(IConfiguration configuration)
    {
        var url = $"{ResolveBaseAddress(configuration)}{HealthEndpoints.LivenessRoute}";

        try
        {
            using var client = new HttpClient { Timeout = ProbeTimeout };
            using var response = await client.GetAsync(url);

            if (response.IsSuccessStatusCode)
            {
                return 0;
            }

            await Console.Error.WriteLineAsync($"health probe: {url} returned {(int)response.StatusCode}");
            return 1;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync($"health probe: {url} failed: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Derives the address to probe from the same <c>ASPNETCORE_URLS</c> the server binds, so
    /// changing the port in one place cannot leave the health check probing the old one.
    /// Wildcard hosts (<c>+</c>, <c>*</c>, <c>0.0.0.0</c>) are bind specifications, not dialable
    /// addresses, so they become loopback here.
    /// </summary>
    private static string ResolveBaseAddress(IConfiguration configuration)
    {
        const string fallback = "http://127.0.0.1:8080";

        var configured = configuration["ASPNETCORE_URLS"] ?? configuration["urls"];
        if (string.IsNullOrWhiteSpace(configured))
        {
            return fallback;
        }

        // ASPNETCORE_URLS may list several endpoints; the first HTTP one is enough to prove the
        // pipeline answers, and avoids the probe tripping over a self-signed TLS certificate.
        var candidate = configured
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(u => u.StartsWith("http://", StringComparison.OrdinalIgnoreCase));

        if (candidate is null)
        {
            return fallback;
        }

        foreach (var wildcard in (string[])["://+:", "://*:", "://0.0.0.0:", "://[::]:"])
        {
            if (candidate.Contains(wildcard, StringComparison.Ordinal))
            {
                candidate = candidate.Replace(wildcard, "://127.0.0.1:", StringComparison.Ordinal);
                break;
            }
        }

        return candidate.TrimEnd('/');
    }
}
