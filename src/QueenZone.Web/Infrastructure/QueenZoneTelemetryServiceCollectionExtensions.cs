using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace QueenZone.Web;

public static class QueenZoneTelemetryServiceCollectionExtensions
{
    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static IServiceCollection AddQueenZoneApplicationInsights(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        ILoggingBuilder logging)
    {
        if (QueenZoneEnvironments.IsAutomatedTestHost(environment))
        {
            return services;
        }

        var connectionString = configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return services;
        }

        var section = configuration.GetSection("ApplicationInsights");
        var tracesPerSecond = section.GetValue<double?>("TracesPerSecond") ?? 0.2;
        var enableLiveMetrics = section.GetValue<bool?>("EnableLiveMetrics") ?? false;
        var enableTraceBasedLogsSampler = section.GetValue<bool?>("EnableTraceBasedLogsSampler") ?? true;
        var sqlSpanMinDurationMs = section.GetValue<int?>("SqlSpanMinDurationMilliseconds") ?? 100;
        var exportedLogLevel = section.GetValue<LogLevel?>("ExportedLogLevel") ?? LogLevel.Warning;

        logging.AddFilter<OpenTelemetryLoggerProvider>(null, exportedLogLevel);
        // The startup warm-up summary is the only way to see cold-start timing in App Insights
        // (request telemetry is sampled); one Information line per process start (#2391, #2629).
        logging.AddFilter<OpenTelemetryLoggerProvider>(StartupWarmupHostedService.LogCategory, LogLevel.Information);
        logging.AddFilter<OpenTelemetryLoggerProvider>(GcRuntimeStartupLog.LogCategory, LogLevel.Information);

        // Azure Monitor 1.6 defaults these to true when unset. Set them before
        // its options initialize, and redact again before exporters receive spans.
        configuration["OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION"] = "false";
        configuration["OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION"] = "false";

        services.AddOpenTelemetry()
            // Processor order matters: this must precede UseAzureMonitor's exporters.
            .WithTracing(tracing => HttpQueryValueRedactionProcessor.AddTo(tracing))
            .WithTracing(tracing => FastSqlSpanFilterProcessor.AddTo(
                tracing, TimeSpan.FromMilliseconds(sqlSpanMinDurationMs)))
            .WithTracing(tracing => SqlDependencyNameProcessor.AddTo(tracing))
            .ConfigureResource(resource => resource.AddService(
                serviceName: "QueenZone.Web",
                serviceNamespace: "QueenZone"))
            .UseAzureMonitor(options =>
            {
                options.ConnectionString = connectionString;
                options.TracesPerSecond = tracesPerSecond;
                options.EnableLiveMetrics = enableLiveMetrics;
                options.EnableTraceBasedLogsSampler = enableTraceBasedLogsSampler;
            })
            .WithTracing(tracing => tracing.AddSource(QueenZoneTelemetry.ActivitySourceName))
            .WithMetrics(metrics => metrics.AddMeter("System.Runtime"));

        return services;
    }
}
