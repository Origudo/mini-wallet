namespace Wallet.Infrastructure.Messaging;

public sealed class ServiceBusOptions
{
    public const string SectionName = "ServiceBus";

    public string ConnectionString { get; set; } = string.Empty;

    public string TopicName { get; set; } = "player-events";

    public string SubscriptionName { get; set; } = "wallet-provisioning";

    /// <summary>Concurrent message handlers per worker instance.</summary>
    public int MaxConcurrentCalls { get; set; } = 1;

    /// <summary>
    /// Base delay before a failed message is abandoned for redelivery. Doubles per delivery
    /// attempt (capped) so a database outage does not exhaust MaxDeliveryCount immediately.
    /// </summary>
    public int TransientRetryDelaySeconds { get; set; } = 2;
}
