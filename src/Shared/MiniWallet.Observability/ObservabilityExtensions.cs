using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;

namespace MiniWallet.Observability;

/// <summary>
/// Central logging configuration shared by the four application processes, so the dashboard,
/// enrichers and property names are identical everywhere.
/// </summary>
public static class ObservabilityExtensions
{
    /// <summary>Seq ingestion URL. Environment variable: <c>Seq__ServerUrl</c>.</summary>
    public const string SeqServerUrlKey = "Seq:ServerUrl";

    /// <summary>Optional Seq API key. Environment variable: <c>Seq__ApiKey</c>.</summary>
    public const string SeqApiKeyKey = "Seq:ApiKey";

    private static readonly object ActivityListenerLock = new();
    private static bool activityListenerRegistered;

    /// <summary>
    /// Adds Serilog as the logging provider (Console + Seq) and enriches every event with
    /// <c>ServiceName</c>, <c>Environment</c>, <c>TraceId</c>, <c>SpanId</c> and <c>CorrelationId</c>.
    /// </summary>
    /// <remarks>
    /// Serilog is used as a provider behind <c>ILogger&lt;T&gt;</c>, not instead of it: the existing
    /// <c>Logging:LogLevel</c> configuration still decides what is emitted. Seq writes are batched in the
    /// background, and an unreachable Seq only drops log events — it never blocks or fails a request,
    /// a transaction or a message.
    /// </remarks>
    public static IHostApplicationBuilder AddMiniWalletObservability(
        this IHostApplicationBuilder builder,
        string serviceName)
    {
        EnsureActivitiesAreAlwaysSampled();

        var configuration = builder.Configuration;
        var seqServerUrl = configuration[SeqServerUrlKey];
        var seqApiKey = configuration[SeqApiKeyKey];

        // Verbose here; the effective level comes from the existing Logging:LogLevel configuration.
        var loggerConfiguration = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .Enrich.FromLogContext()
            .Enrich.WithProperty("ServiceName", serviceName)
            .Enrich.WithProperty("Environment", builder.Environment.EnvironmentName)
            .Enrich.With<ActivityLogEnricher>()
            .WriteTo.Console(
                outputTemplate:
                "[{Timestamp:HH:mm:ss} {Level:u3}] {ServiceName} {Message:lj} [trace {TraceId}]{NewLine}{Exception}");

        if (Uri.TryCreate(seqServerUrl, UriKind.Absolute, out var seqUri))
        {
            loggerConfiguration = string.IsNullOrWhiteSpace(seqApiKey)
                ? loggerConfiguration.WriteTo.Seq(
                    serverUrl: seqUri.ToString(),
                    period: TimeSpan.FromSeconds(2),
                    batchPostingLimit: 200)
                : loggerConfiguration.WriteTo.Seq(
                    serverUrl: seqUri.ToString(),
                    apiKey: seqApiKey,
                    period: TimeSpan.FromSeconds(2),
                    batchPostingLimit: 200);
        }

        var logger = loggerConfiguration.CreateLogger();

        // Replace the default providers so Console output is emitted once, by Serilog.
        // The SerilogLoggerProvider is added directly (rather than via AddSerilog) because AddSerilog
        // installs a provider-level Trace filter that would bypass the existing Logging:LogLevel rules.
        // Registering it plainly keeps the configured category filters authoritative - behaviour unchanged.
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new SerilogLoggerProvider(logger, dispose: true));

        return builder;
    }

    /// <summary>
    /// Activities are only created when something listens to the source. Enabling a listener that samples
    /// everything makes <c>Activity.Current</c> available in every process, which is what supplies
    /// <c>TraceId</c> to the enricher and the W3C parent id to outgoing Service Bus messages.
    /// </summary>
    private static void EnsureActivitiesAreAlwaysSampled()
    {
        if (activityListenerRegistered)
        {
            return;
        }

        lock (ActivityListenerLock)
        {
            if (activityListenerRegistered)
            {
                return;
            }

            ActivitySource.AddActivityListener(new ActivityListener
            {
                ShouldListenTo = static _ => true,
                Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                SampleUsingParentId = static (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded
            });

            activityListenerRegistered = true;
        }
    }
}
