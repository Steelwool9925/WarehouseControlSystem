using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WarehouseControl.Api.Services;
using WarehouseControl.Tests.Support;

namespace WarehouseControl.Tests.Endpoints;

public class HealthEndpointsTests
{
    // Same fresh-factory-per-test convention as EndpointsTests, with one addition: the
    // readiness tests have to be the only thing stamping the heartbeat, or the once-per-second
    // background tick races every assertion about *not* being ready. Removing that one hosted
    // service leaves the rest of the host — including the web server, itself an IHostedService
    // — intact.
    private static WebApplicationFactory<Program> NewFactoryWithoutSimulation(
        TimeProvider? clock = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                var simulation = services.Single(descriptor =>
                    descriptor.ImplementationType == typeof(FleetSimulationService));
                services.Remove(simulation);

                if (clock is not null)
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(clock);
                }
            }));

    [Fact]
    public async Task Healthz_AnswersOk_EvenWithTheSimulationNotRunning()
    {
        // Liveness must not depend on the simulation. If it did, a stalled tick would get the
        // container restarted rather than drained — the opposite of what is wanted.
        await using var factory = NewFactoryWithoutSimulation();
        var client = factory.CreateClient();

        var response = await client.GetAsync("/healthz");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("healthy", body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Readyz_BeforeTheFirstTick_Returns503()
    {
        await using var factory = NewFactoryWithoutSimulation();
        var client = factory.CreateClient();

        var response = await client.GetAsync("/readyz");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        // Seeding happens at startup, so the failing half here is specifically the simulation.
        // The payload has to say which, or an operator cannot tell a cold start from a stall.
        Assert.True(body.GetProperty("seeded").GetBoolean());
        Assert.False(body.GetProperty("simulationFresh").GetBoolean());
    }

    [Fact]
    public async Task Readyz_OnceTheSimulationIsTicking_Returns200()
    {
        await using var factory = NewFactoryWithoutSimulation();
        var client = factory.CreateClient();
        factory.Services.GetRequiredService<SimulationHeartbeat>().Stamp();

        var response = await client.GetAsync("/readyz");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ready", body.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, body.GetProperty("lastTick").ValueKind);
    }

    [Fact]
    public async Task Readyz_WhenTheSimulationGoesStale_ReturnsTo503_WhileLivenessHolds()
    {
        var clock = new FakeTimeProvider();
        await using var factory = NewFactoryWithoutSimulation(clock);
        var client = factory.CreateClient();
        factory.Services.GetRequiredService<SimulationHeartbeat>().Stamp();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/readyz")).StatusCode);

        clock.Advance(SimulationHeartbeat.StalenessThreshold + TimeSpan.FromSeconds(1));

        // Same process, still answering liveness — only readiness flips. This divergence is
        // the entire reason the two probes are separate routes rather than one alias.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/healthz")).StatusCode);
        Assert.Equal(
            HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/readyz")).StatusCode);
    }

    [Fact]
    public async Task Root_IdentifiesTheService()
    {
        await using var factory = NewFactoryWithoutSimulation();
        var client = factory.CreateClient();

        var response = await client.GetAsync("/");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("warehouse-control-api", body.GetProperty("service").GetString());
    }
}
