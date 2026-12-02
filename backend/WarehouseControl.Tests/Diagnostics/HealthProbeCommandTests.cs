using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using WarehouseControl.Api.Diagnostics;

namespace WarehouseControl.Tests.Diagnostics;

/// <summary>
/// The probe is what Docker runs to decide whether to restart the container, so these exercise
/// it over a real socket rather than a <c>TestServer</c>. A <c>TestServer</c> would prove the
/// handler works while skipping the two things that actually go wrong in a container: parsing
/// <c>ASPNETCORE_URLS</c>, and the fact that a wildcard bind address cannot be dialled.
/// </summary>
public class HealthProbeCommandTests
{
    [Theory]
    [InlineData(new string[] { }, false)]
    [InlineData(new[] { "--healthcheck" }, true)]
    [InlineData(new[] { "--urls", "http://+:8080", "--healthcheck" }, true)]
    [InlineData(new[] { "--healthcheckish" }, false)]
    public void IsRequestedBy_recognises_only_the_exact_flag(string[] args, bool expected)
    {
        Assert.Equal(expected, HealthProbeCommand.IsRequestedBy(args));
    }

    /// <summary>
    /// The container binds a wildcard, which is a bind specification and not a dialable host.
    /// A probe that passed <c>http://+:8080</c> to <c>HttpClient</c> verbatim would fail against
    /// a perfectly healthy process, so this is the case most worth pinning down.
    /// </summary>
    [Theory]
    [InlineData("http://+:{0}")]
    [InlineData("http://*:{0}")]
    [InlineData("http://0.0.0.0:{0}")]
    [InlineData("http://127.0.0.1:{0}")]
    [InlineData("http://localhost:{0}")]
    public async Task Healthy_server_is_reported_healthy_for_every_bind_form(string urlTemplate)
    {
        var port = GetFreePort();
        await using var server = await StartLivenessServerAsync(port);

        var exitCode = await HealthProbeCommand.RunAsync(
            ConfigurationWith("ASPNETCORE_URLS", string.Format(urlTemplate, port)));

        Assert.Equal(0, exitCode);
    }

    /// <summary>
    /// Several bind endpoints is normal once TLS is in play. The probe should pick the plain
    /// HTTP one rather than the first one, so it never trips over a self-signed certificate.
    /// </summary>
    [Fact]
    public async Task Https_endpoint_listed_first_does_not_stop_the_probe()
    {
        var port = GetFreePort();
        await using var server = await StartLivenessServerAsync(port);

        var exitCode = await HealthProbeCommand.RunAsync(
            ConfigurationWith("ASPNETCORE_URLS", $"https://+:9443;http://+:{port}"));

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task Nothing_listening_is_reported_unhealthy()
    {
        var exitCode = await HealthProbeCommand.RunAsync(
            ConfigurationWith("ASPNETCORE_URLS", $"http://+:{GetFreePort()}"));

        Assert.Equal(1, exitCode);
    }

    /// <summary>
    /// A server that answers, but not with success, is unhealthy — being reachable is not the
    /// same as being alive, and conflating them would mean a container stuck returning 500
    /// never gets restarted.
    /// </summary>
    [Fact]
    public async Task Server_answering_with_an_error_is_reported_unhealthy()
    {
        var port = GetFreePort();
        await using var server = await StartLivenessServerAsync(port, statusCode: 503);

        var exitCode = await HealthProbeCommand.RunAsync(
            ConfigurationWith("ASPNETCORE_URLS", $"http://+:{port}"));

        Assert.Equal(1, exitCode);
    }

    /// <summary>
    /// With no configuration at all the probe falls back to the port the Dockerfile sets, so an
    /// image whose environment was wiped still probes the right place rather than crashing.
    /// </summary>
    [Fact]
    public async Task Unconfigured_probe_falls_back_to_the_container_default_port()
    {
        await using var server = await StartLivenessServerAsync(8080);

        var exitCode = await HealthProbeCommand.RunAsync(
            new ConfigurationBuilder().Build());

        Assert.Equal(0, exitCode);
    }

    private static IConfiguration ConfigurationWith(string key, string value) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [key] = value })
            .Build();

    /// <summary>
    /// A real Kestrel on loopback serving only <c>/healthz</c> — the smallest thing the probe
    /// can legitimately succeed against.
    /// </summary>
    private static async Task<WebApplication> StartLivenessServerAsync(int port, int statusCode = 200)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");

        var app = builder.Build();
        app.MapGet("/healthz", () => Results.StatusCode(statusCode));

        await app.StartAsync();
        return app;
    }

    private static int GetFreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
