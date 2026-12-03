using System.Diagnostics;
using Serilog.Core;
using Serilog.Events;

namespace MiniWallet.Observability;

/// <summary>
/// Adds the ambient W3C trace identifiers to every log event as <c>TraceId</c>, <c>SpanId</c> and
/// <c>CorrelationId</c>. Properties pushed through <c>LogContext</c> (for example the outbox or
/// Service Bus message id) take precedence, so an async workflow can override the correlation id.
/// </summary>
public sealed class ActivityLogEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var activity = Activity.Current;
        if (activity is null)
        {
            return;
        }

        if (activity.IdFormat == ActivityIdFormat.W3C)
        {
            var traceId = activity.TraceId.ToHexString();
            var spanId = activity.SpanId.ToHexString();

            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("TraceId", traceId));
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("SpanId", spanId));
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("CorrelationId", traceId));
            return;
        }

        if (!string.IsNullOrEmpty(activity.Id))
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("TraceId", activity.Id));
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("CorrelationId", activity.Id));
        }
    }
}
