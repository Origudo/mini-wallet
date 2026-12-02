using Azure.Messaging.ServiceBus;
using Wallet.Infrastructure.Messaging;

namespace Wallet.Worker;

/// <summary>
/// Receives <c>PlayerRegistered</c> messages from the wallet-provisioning subscription.
/// A message is completed only after the provisioning transaction has committed;
/// transient failures abandon it for redelivery and invalid payloads are dead-lettered.
/// Several instances can run concurrently: the inbox and unique indexes prevent duplicates.
/// </summary>
public sealed class WalletProvisioningWorker(
    ServiceBusProcessor processor,
    IServiceScopeFactory scopeFactory,
    ServiceBusOptions options,
    ILogger<WalletProvisioningWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        processor.ProcessMessageAsync += OnMessageAsync;
        processor.ProcessErrorAsync += OnErrorAsync;

        logger.LogInformation(
            "Wallet provisioning worker started on {Topic}/{Subscription} (max concurrent calls {MaxConcurrentCalls})",
            options.TopicName,
            options.SubscriptionName,
            options.MaxConcurrentCalls);

        await processor.StartProcessingAsync(stoppingToken);

        try
        {
            // The processor owns the receive loop; wait until shutdown is requested.
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown.
        }
        finally
        {
            await processor.StopProcessingAsync(CancellationToken.None);
            logger.LogInformation("Wallet provisioning worker stopped");
        }
    }

    private async Task OnMessageAsync(ProcessMessageEventArgs args)
    {
        using var scope = scopeFactory.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<PlayerRegisteredMessageHandler>();

        var result = await handler.HandleAsync(
            args.Message.MessageId,
            args.Message.Body.ToString(),
            args.CancellationToken);

        switch (result.Outcome)
        {
            case MessageHandlingOutcome.Processed:
            case MessageHandlingOutcome.Duplicate:
                await args.CompleteMessageAsync(args.Message, args.CancellationToken);
                break;

            case MessageHandlingOutcome.InvalidPayload:
                logger.LogWarning(
                    "Dead-lettering message {MessageId}: {Reason}",
                    args.Message.MessageId,
                    result.Detail);
                await args.DeadLetterMessageAsync(
                    args.Message,
                    "InvalidPayload",
                    result.Detail ?? "The message payload is invalid.",
                    args.CancellationToken);
                break;

            default:
                var retryDelay = RetryDelay(args.Message.DeliveryCount, options.TransientRetryDelaySeconds);
                logger.LogWarning(
                    "Abandoning message {MessageId} for redelivery in {RetryDelay}s (delivery count {DeliveryCount}): {Reason}",
                    args.Message.MessageId,
                    retryDelay.TotalSeconds,
                    args.Message.DeliveryCount,
                    result.Detail);

                try
                {
                    await Task.Delay(retryDelay, args.CancellationToken);
                }
                catch (OperationCanceledException)
                {
                    // Shutting down; abandon immediately so another instance can take over.
                }

                await args.AbandonMessageAsync(args.Message, cancellationToken: args.CancellationToken);
                break;
        }
    }

    /// <summary>Exponential backoff (2, 4, 8, 16, 30s...) so broker delivery attempts last longer than a blip.</summary>
    private static TimeSpan RetryDelay(int deliveryCount, int baseSeconds)
    {
        var seconds = baseSeconds * Math.Pow(2, Math.Clamp(deliveryCount - 1, 0, 5));
        return TimeSpan.FromSeconds(Math.Min(seconds, 30));
    }

    private Task OnErrorAsync(ProcessErrorEventArgs args)
    {
        // The processor recovers from these; they are logged so failures are never silent.
        logger.LogError(
            args.Exception,
            "Service Bus error in {ErrorSource} on {Topic}/{Subscription}",
            args.ErrorSource,
            options.TopicName,
            options.SubscriptionName);

        return Task.CompletedTask;
    }
}
