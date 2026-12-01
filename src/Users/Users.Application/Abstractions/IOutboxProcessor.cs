namespace Users.Application.Abstractions;

/// <summary>Claims and publishes pending outbox messages, recording the outcome.</summary>
public interface IOutboxProcessor
{
    /// <returns>The number of messages published during this pass.</returns>
    Task<int> ProcessPendingAsync(CancellationToken cancellationToken);
}
