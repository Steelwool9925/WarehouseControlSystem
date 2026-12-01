using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace WarehouseControl.Tests.Endpoints;

/// <summary>
/// The CORS allow-list is read from configuration so one build runs in every environment.
/// These assert both halves of that: a configured origin is honoured, and an unconfigured one
/// is not — a policy that allowed everything would pass the first test and fail the second.
/// </summary>
public class CorsConfigurationTests
{
    private const string ConfiguredOrigin = "https://warehouse.example.test";
    private const string DevServerOrigin = "http://localhost:5173";

    private static WebApplicationFactory<Program> NewFactoryAllowing(string origin) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("Cors:AllowedOrigins:0", origin));

    [Fact]
    public async Task ConfiguredOrigin_GetsTheAllowHeaderBack()
    {
        await using var factory = NewFactoryAllowing(ConfiguredOrigin);
        var client = factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/robots");
        request.Headers.Add("Origin", ConfiguredOrigin);

        var response = await client.SendAsync(request);

        Assert.Equal(
            ConfiguredOrigin,
            Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
    }

    [Fact]
    public async Task UnconfiguredOrigin_GetsNoAllowHeader()
    {
        await using var factory = NewFactoryAllowing(ConfiguredOrigin);
        var client = factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/robots");
        request.Headers.Add("Origin", "https://not-the-frontend.example.test");

        var response = await client.SendAsync(request);

        // CORS is enforced by the browser noticing this header's absence, so absence is the
        // assertion; the response body itself is still produced server-side.
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task ConfiguringOneOrigin_ReplacesTheDefaultRatherThanAddingToIt()
    {
        await using var factory = NewFactoryAllowing(ConfiguredOrigin);
        var client = factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/robots");
        request.Headers.Add("Origin", DevServerOrigin);

        var response = await client.SendAsync(request);

        // A deployed environment that sets its own origin should not silently keep trusting
        // localhost as well.
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task WithNothingConfigured_TheDevServerOriginIsStillAllowed()
    {
        // Preserves today's behaviour exactly: `npm run dev` against `dotnet run` needs no
        // configuration, which is the whole point of defaulting rather than requiring.
        await using var factory = new WebApplicationFactory<Program>();
        var client = factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/robots");
        request.Headers.Add("Origin", DevServerOrigin);

        var response = await client.SendAsync(request);

        Assert.Equal(
            DevServerOrigin,
            Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
    }
}
