namespace Users.Application.Outbox;

/// <summary>Outbox processing settings, bound from the "Outbox" configuration section.</summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>Maximum number of messages claimed per pass.</summary>
    public int BatchSize { get; set; } = 20;

    /// <summary>How long a claim is valid before another worker may reclaim the message.</summary>
    public int LeaseSeconds { get; set; } = 60;

    /// <summary>Delay between processing passes.</summary>
    public int PollIntervalSeconds { get; set; } = 5;

    /// <summary>Identifies this worker in the <c>LockedBy</c> claim token.</summary>
    public string WorkerId { get; set; } = Environment.MachineName;
}
