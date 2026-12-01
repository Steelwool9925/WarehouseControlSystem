using System.Reflection;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using WarehouseControl.Api.Endpoints;

namespace WarehouseControl.Api.Observability;

/// <summary>
/// Wires the three OpenTelemetry signals — traces, metrics and logs — onto one OTLP endpoint,
/// following the same <c>Add*</c>/<c>Map*</c> extension convention the endpoint groups use so
/// <c>Program.cs</c> stays a readable list of decisions.
/// </summary>
public static class ObservabilityRegistration
{
    /// <summary>
    /// Identifies this process in every signal. Overridable with <c>OTEL_SERVICE_NAME</c>, which
    /// is the variable an operator will already expect to work.
    /// </summary>
    public const string DefaultServiceName = "warehouse-control-api";

    /// <summary>
    /// The standard variable naming the collector, e.g. <c>http://otel-collector:4318</c>. Its
    /// presence is what turns exporting on; the SDK reads the value itself, along with
    /// <c>OTEL_EXPORTER_OTLP_PROTOCOL</c> and the other standard OTLP variables.
    /// </summary>
    public const string OtlpEndpointVariable = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>
    /// Registers the domain instruments always, and the OpenTelemetry SDK only when an OTLP
    /// endpoint is configured.
    /// </summary>
    /// <remarks>
    /// The split matters in two directions. Instruments are framework types that cost nothing
    /// when nobody is listening, so the domain code records unconditionally and never has to ask
    /// whether telemetry is on. The SDK, by contrast, would otherwise start a background exporter
    /// aimed at its default <c>localhost:4318</c> and log a failure every few seconds during a
    /// plain <c>dotnet run</c> or an in-process test run — so with no endpoint configured, no
    /// exporter is created at all. Exporting is a deployment concern; nothing in the application
    /// changes shape when it is absent.
    /// </remarks>
    public static WebApplicationBuilder AddWarehouseObservability(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<WarehouseMetrics>();

        if (string.IsNullOrWhiteSpace(builder.Configuration[OtlpEndpointVariable]))
        {
            return builder;
        }

        var serviceName = builder.Configuration["OTEL_SERVICE_NAME"] is { Length: > 0 } configured
            ? configured
            : DefaultServiceName;

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(
                    serviceName: serviceName,
                    serviceVersion: ServiceVersion,
                    // In Kubernetes this is the pod name, which is exactly what someone reading a
                    // trace needs in order to know which replica produced it.
                    serviceInstanceId: Environment.MachineName)
                .AddAttributes([
                    new KeyValuePair<string, object>(
                        "deployment.environment.name",
                        builder.Environment.EnvironmentName),
                ]))
            .WithTracing(tracing => tracing
                .AddSource(WarehouseTelemetry.Name)
                .AddAspNetCoreInstrumentation(options => options.Filter = IsNotProbeRequest)
                .AddHttpClientInstrumentation()
                .AddOtlpExporter())
            .WithMetrics(metrics => metrics
                .AddMeter(WarehouseMetrics.MeterName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                // Attaches the trace id of a sampled request to the latency buckets it lands in,
                // which is what makes a slow point on a histogram one click from the trace that
                // caused it instead of a number with no way back to a request.
                .SetExemplarFilter(ExemplarFilterType.TraceBased)
                .AddOtlpExporter());

        builder.Logging.AddOpenTelemetry(logging =>
        {
            // The rendered message as well as the template: a log viewer should show the line a
            // human wrote, while the structured parameters stay queryable alongside it.
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
            logging.AddOtlpExporter();
        });

        return builder;
    }

    /// <summary>
    /// Keeps liveness and readiness polling out of the traces. An orchestrator probes both
    /// routes every few seconds forever; those spans would outnumber real traffic and none of
    /// them describes anything a reader is looking for. They remain visible as metrics and in
    /// the probe's own 200/503 answer.
    /// </summary>
    private static bool IsNotProbeRequest(HttpContext context) =>
        !context.Request.Path.StartsWithSegments(HealthEndpoints.LivenessRoute) &&
        !context.Request.Path.StartsWithSegments(HealthEndpoints.ReadinessRoute);

    private static string ServiceVersion =>
        typeof(ObservabilityRegistration).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion
            // The informational version carries a source-revision suffix when the build knows
            // one; a resource attribute wants the version, not the commit.
            .Split('+')[0]
        ?? "0.0.0";
}
