namespace Users.Application.Abstractions;

/// <summary>Publishes integration events to the message broker.</summary>
public interface IEventPublisher
{
    Task PublishAsync(Guid messageId, string eventType, string payload, CancellationToken cancellationToken);
}
