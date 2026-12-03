using Wallet.Application.Provisioning;
using Wallet.Domain.Common;

namespace Wallet.Worker;

public enum MessageHandlingOutcome
{
    /// <summary>Wallets were provisioned by this delivery.</summary>
    Processed,

    /// <summary>Already handled (same message id, or the player already has wallets).</summary>
    Duplicate,

    /// <summary>The message can never succeed; send it to the dead-letter queue.</summary>
    InvalidPayload,

    /// <summary>Transient failure; abandon the message so it is redelivered.</summary>
    TransientFailure
}

public sealed record MessageHandlingResult(MessageHandlingOutcome Outcome, string? Detail = null);

/// <summary>
/// Decides what a single <c>PlayerRegistered</c> delivery should do. Kept free of
/// Service Bus types so the decision can be tested without a broker.
/// </summary>
public sealed class PlayerRegisteredMessageHandler(
    WalletProvisioningService provisioning,
    ILogger<PlayerRegisteredMessageHandler> logger)
{
    public async Task<MessageHandlingResult> HandleAsync(
        string? messageId,
        string? payload,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(messageId))
        {
            return new MessageHandlingResult(MessageHandlingOutcome.InvalidPayload, "The message has no MessageId.");
        }

        if (!PlayerRegisteredIntegrationEvent.TryParse(payload, out var registered) || registered is null)
        {
            return new MessageHandlingResult(MessageHandlingOutcome.InvalidPayload, "Payload is not a valid PlayerRegistered event.");
        }

        if (registered.PlayerId == Guid.Empty)
        {
            return new MessageHandlingResult(MessageHandlingOutcome.InvalidPayload, "Payload has no PlayerId.");
        }

        if (string.IsNullOrWhiteSpace(registered.SubjectId))
        {
            return new MessageHandlingResult(MessageHandlingOutcome.InvalidPayload, "Payload has no SubjectId.");
        }

        try
        {
            var result = await provisioning.ProvisionAsync(messageId, registered, cancellationToken);

            switch (result)
            {
                case WalletProvisioningResult.Provisioned:
                    logger.LogInformation(
                        "Provisioned USD, EUR and BTC wallets for player {PlayerId} from message {MessageId}",
                        registered.PlayerId,
                        messageId);
                    return new MessageHandlingResult(MessageHandlingOutcome.Processed);

                case WalletProvisioningResult.Duplicate:
                    logger.LogWarning(
                        "Duplicate message {MessageId} detected for player {PlayerId}; wallets already provisioned, skipping",
                        messageId,
                        registered.PlayerId);
                    return new MessageHandlingResult(MessageHandlingOutcome.Duplicate, result.ToString());

                default:
                    logger.LogInformation(
                        "Skipped provisioning for player {PlayerId} from message {MessageId}: {Result}",
                        registered.PlayerId,
                        messageId,
                        result);
                    return new MessageHandlingResult(MessageHandlingOutcome.Duplicate, result.ToString());
            }
        }
        catch (DomainException exception)
        {
            // Invalid data or an inconsistent wallet set: retrying will not help.
            return new MessageHandlingResult(MessageHandlingOutcome.InvalidPayload, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Provisioning failed for message {MessageId}; the message will be retried",
                messageId);
            return new MessageHandlingResult(MessageHandlingOutcome.TransientFailure, exception.Message);
        }
    }
}
