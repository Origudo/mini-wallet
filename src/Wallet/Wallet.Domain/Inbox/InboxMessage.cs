using Wallet.Domain.Common;

namespace Wallet.Domain.Inbox;

/// <summary>
/// Record of an incoming integration event that has already been processed. It is
/// written in the same transaction as the resulting wallet change, so a redelivered
/// event can be detected by its message id and skipped.
/// </summary>
public sealed class InboxMessage
{
    public const int MessageIdMaxLength = 200;
    public const int EventTypeMaxLength = 200;

    private InboxMessage()
    {
    }

    private InboxMessage(string messageId, string eventType, DateTimeOffset processedAt)
    {
        MessageId = messageId;
        EventType = eventType;
        ProcessedAt = processedAt;
    }

    /// <summary>Unique identifier of the processed message (primary key).</summary>
    public string MessageId { get; private set; } = null!;

    public string EventType { get; private set; } = null!;

    public DateTimeOffset ProcessedAt { get; private set; }

    public static InboxMessage Record(string? messageId, string? eventType, DateTimeOffset processedAt)
    {
        var id = messageId?.Trim();
        if (string.IsNullOrEmpty(id))
        {
            throw new DomainException("Message id is required.");
        }

        if (id.Length > MessageIdMaxLength)
        {
            throw new DomainException($"Message id cannot exceed {MessageIdMaxLength} characters.");
        }

        var type = eventType?.Trim();
        if (string.IsNullOrEmpty(type))
        {
            throw new DomainException("Event type is required.");
        }

        if (type.Length > EventTypeMaxLength)
        {
            throw new DomainException($"Event type cannot exceed {EventTypeMaxLength} characters.");
        }

        return new InboxMessage(id, type, processedAt);
    }
}
