using Users.Application.Abstractions;
using Users.Application.Outbox;

namespace Users.Worker;

/// <summary>
/// Periodically claims and publishes pending outbox messages. Each pass runs in
/// its own scope because the DbContext and outbox processor are scoped services.
/// Several instances may run concurrently; claiming is atomic and lease based.
/// </summary>
public sealed class OutboxPublisherWorker(
    IServiceScopeFactory scopeFactory,
    OutboxOptions options,
    ILogger<OutboxPublisherWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, options.PollIntervalSeconds));

        logger.LogInformation(
            "Outbox publisher {WorkerId} started (batch size {BatchSize}, lease {LeaseSeconds}s, poll interval {PollIntervalSeconds}s)",
            options.WorkerId,
            options.BatchSize,
            options.LeaseSeconds,
            interval.TotalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<IOutboxProcessor>();
                var published = await processor.ProcessPendingAsync(stoppingToken);

                if (published > 0)
                {
                    logger.LogInformation("Published {Count} outbox message(s)", published);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Outbox processing failed; retrying in {Interval}", interval);
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}