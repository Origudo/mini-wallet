using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using MiniWallet.Observability;
using Users.Application.Abstractions;

namespace Users.Infrastructure.Messaging;

/// <summary>
/// Publishes integration events to the Azure Service Bus emulator. The outbox
/// message id becomes the Service Bus message id so consumers can deduplicate
/// redelivered events.
/// </summary>
/// <remarks>
/// The outbox message id is also copied to <c>CorrelationId</c> and the <c>correlationId</c> application
/// property. The send runs inside a W3C activity, so the SDK stamps <c>Diagnostic-Id</c> (traceparent) on the
/// message and the consumer continues the same trace.
/// </remarks>
public sealed class ServiceBusEventPublisher : IEventPublisher, IAsyncDisposable
{
    public const string EventTypeProperty = "eventType";

    public const string CorrelationIdProperty = "correlationId";

    private readonly ServiceBusSender sender;
    private readonly ILogger<ServiceBusEventPublisher> logger;

    public ServiceBusEventPublisher(
        ServiceBusClient client,
        ServiceBusOptions options,
        ILogger<ServiceBusEventPublisher> logger)
    {
        this.logger = logger;
        sender = client.CreateSender(options.TopicName);
    }

    public async Task PublishAsync(Guid messageId, string eventType, string payload, CancellationToken cancellationToken)
    {
        using var activity = MessagingTelemetry.StartSpan("outbox.publish");
        activity?.SetTag("messaging.message_id", messageId);
        activity?.SetTag("messaging.event_type", eventType);

        var correlationId = messageId.ToString();
        var message = new ServiceBusMessage(payload)
        {
            MessageId = correlationId,
            CorrelationId = correlationId,
            Subject = eventType,
            ContentType = "application/json"
        };
        message.ApplicationProperties[EventTypeProperty] = eventType;
        message.ApplicationProperties[CorrelationIdProperty] = correlationId;

        await sender.SendMessageAsync(message, cancellationToken);

        logger.LogInformation(
            "Published {EventType} event {MessageId} with correlation id {CorrelationId}",
            eventType,
            messageId,
            correlationId);
    }

    public async ValueTask DisposeAsync() => await sender.DisposeAsync();
}
