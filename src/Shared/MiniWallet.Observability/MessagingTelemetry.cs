using System.Diagnostics;

namespace MiniWallet.Observability;

/// <summary>
/// Creates lightweight W3C activities for hops that no framework instruments for us.
/// </summary>
/// <remarks>
/// The activity is only used as ambient context: <see cref="ActivityLogEnricher"/> turns it into
/// <c>TraceId</c>/<c>SpanId</c> log properties and the Service Bus SDK copies the W3C
/// <c>traceparent</c> into the message's <c>Diagnostic-Id</c> application property, so the consumer
/// continues the same trace. Nothing is exported; Seq receives the ids as log properties.
/// </remarks>
public static class MessagingTelemetry
{
    /// <summary>Starts a span whose parent is <paramref name="parentId"/> when one is supplied.</summary>
    public static Activity? StartSpan(string name, string? parentId = null)
    {
        var activity = new Activity(name);
        activity.SetIdFormat(ActivityIdFormat.W3C);

        if (!string.IsNullOrWhiteSpace(parentId))
        {
            activity.SetParentId(parentId);
        }

        return activity.Start();
    }
}
