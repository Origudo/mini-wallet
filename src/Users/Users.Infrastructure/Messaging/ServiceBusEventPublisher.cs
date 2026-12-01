using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Users.Application.Abstractions;

namespace Users.Infrastructure.Messaging;

/// <summary>
/// Publishes integration events to the Azure Service Bus emulator. The outbox
/// message id becomes the Service Bus message id so consumers can deduplicate
/// redelivered events.
/// </summary>
public sealed class ServiceBusEventPublisher : IEventPublisher, IAsyncDisposable
{
    public const string EventTypeProperty = "eventType";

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
        var message = new ServiceBusMessage(payload)
        {
            MessageId = messageId.ToString(),
            Subject = eventType,
            ContentType = "application/json"
        };
        message.ApplicationProperties[EventTypeProperty] = eventType;

        await sender.SendMessageAsync(message, cancellationToken);

        logger.LogInformation("Published {EventType} event {MessageId}", eventType, messageId);
    }

    public async ValueTask DisposeAsync() => await sender.DisposeAsync();
}
