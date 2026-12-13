using System.Diagnostics;
using DocuPulse.Application.Observability;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace DocuPulse.Api.Observability;

public static class ObservabilityExtensions
{
    public static WebApplicationBuilder AddDocuPulseObservability(this WebApplicationBuilder builder)
    {
        string serviceName = Environment.GetEnvironmentVariable("OTEL_SERVICE_NAME") ?? "DocuPulse.Api";

        // 1. Serilog JSON Structured Logging + TraceId/SpanId korelasyonu
        //    writeToProviders: true sayesinde OpenTelemetry log exporter da Aspire Dashboard'a log akıtır
        builder.Host.UseSerilog((context, _, loggerConfig) =>
        {
            loggerConfig
                .MinimumLevel.Information()
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .MinimumLevel.Override("System.Net.Http", LogEventLevel.Warning)
                .Enrich.FromLogContext()
                .Enrich.With(new TraceContextEnricher())
                .Enrich.WithProperty("ServiceName", serviceName)
                .WriteTo.Console(new CompactJsonFormatter());
        }, writeToProviders: true);

        // 2. OpenTelemetry (Traces + Metrics + Logs -> OTLP -> .NET Aspire Dashboard)
        builder.Services
            .AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName, serviceVersion: "1.0.0"))
            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation(o => o.RecordException = true)
                    .AddHttpClientInstrumentation()
                    .AddSource(DocuPulseTelemetry.ActivitySourceName)
                    .AddOtlpExporter();
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddMeter(DocuPulseTelemetry.MeterName)
                    .AddOtlpExporter();
            });

        builder.Logging.ClearProviders();
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
            logging.AddOtlpExporter();
        });

        // 3. Health Checks (PostgreSQL pgvector + Redis PING)
        builder.Services
            .AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres")
            .AddCheck<RedisHealthCheck>("redis");

        return builder;
    }

    private sealed class TraceContextEnricher : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
        {
            Activity? activity = Activity.Current;
            if (activity is null)
            {
                return;
            }

            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("TraceId", activity.TraceId.ToString()));
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("SpanId", activity.SpanId.ToString()));
        }
    }
}