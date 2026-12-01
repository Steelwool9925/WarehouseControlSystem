using System.Text.Json.Serialization;
using WarehouseControl.Api.Diagnostics;
using WarehouseControl.Api.Endpoints;
using WarehouseControl.Api.Observability;
using WarehouseControl.Api.Services;
using WarehouseControl.Api.State;

// Docker's HEALTHCHECK re-invokes this same executable rather than calling a shell or an HTTP
// client, because the runtime image is chiselled and deliberately contains neither. Checked
// before the host builder exists: --healthcheck is a mode switch, not configuration, and the
// command-line configuration provider rejects a valueless flag.
if (HealthProbeCommand.IsRequestedBy(args))
{
    return await HealthProbeCommand.RunAsync(
        new ConfigurationBuilder().AddEnvironmentVariables().Build());
}

const string FrontendCorsPolicy = "Frontend";

// The dev server's origin. Kept as the default so `npm run dev` against `dotnet run` needs no
// configuration at all; every other environment overrides it (see below).
const string DefaultFrontendOrigin = "http://localhost:5173";

var builder = WebApplication.CreateBuilder(args);

// TimeProvider is registered rather than used statically so anything time-dependent — currently
// the simulation heartbeat — can be driven by a fake clock in tests instead of by sleeping.
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddSingleton<WarehouseState>();
builder.Services.AddSingleton<SimulationHeartbeat>();
builder.Services.AddSingleton<DispatchService>();
builder.Services.AddHostedService<FleetSimulationService>();

// Domain instruments always; OTLP export only where an endpoint says where to send it. The
// instruments are recorded by the services registered above, so this has to come before the
// first of them is resolved — which the hosted service does at startup.
builder.AddWarehouseObservability();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

// Allowed origins come from configuration so the same build runs anywhere:
//   Cors__AllowedOrigins__0=https://warehouse.example.com
// In containers the frontend is served same-origin behind its own reverse proxy, so CORS is not
// load-bearing there at all — this exists for local development, where the Vite dev server and
// the API genuinely are two different origins.
var allowedOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .Get<string[]>() is { Length: > 0 } configured
    ? configured
    : [DefaultFrontendOrigin];

builder.Services.AddCors(options =>
{
    options.AddPolicy(FrontendCorsPolicy, policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

app.UseCors(FrontendCorsPolicy);

app.Services.GetRequiredService<WarehouseState>().Seed();

// Service identity, so hitting the root of a running container says what it is rather than
// leaving the reader to guess whether they reached the right process.
app.MapGet("/", () => Results.Ok(new
{
    service = "warehouse-control-api",
    status = "running",
}));

app.MapHealthEndpoints();
app.MapRobotEndpoints();
app.MapInventoryEndpoints();
app.MapOrderEndpoints();
app.MapTaskEndpoints();
app.MapDispatchEndpoints();
app.MapKpiEndpoints();

app.Run();

return 0;

// Exposes the generated Program class to WebApplicationFactory<Program> in the test project.
public partial class Program;
