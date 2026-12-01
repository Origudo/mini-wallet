namespace Users.Application.Outbox;

/// <summary>
/// Integration event stored in the same transaction as the state change and
/// published later by the Users Worker (transactional outbox pattern).
/// </summary>
public sealed class OutboxMessage
{
    public const int TypeMaxLength = 200;
    public const int LastErrorMaxLength = 2000;
    public const int LockedByMaxLength = 200;

    private OutboxMessage()
    {
    }

    private OutboxMessage(Guid id, string type, string payload, DateTimeOffset occurredAt)
    {
        Id = id;
        Type = type;
        Payload = payload;
        OccurredAt = occurredAt;
    }

    public Guid Id { get; private set; }

    public string Type { get; private set; } = null!;

    public string Payload { get; private set; } = null!;

    public DateTimeOffset OccurredAt { get; private set; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    public int AttemptCount { get; private set; }

    public DateTimeOffset? NextAttemptAt { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>Unique claim token of the worker currently holding the lease.</summary>
    public string? LockedBy { get; private set; }

    /// <summary>When the claim lease expires; another worker may claim afterwards.</summary>
    public DateTimeOffset? LockedUntil { get; private set; }

    public bool IsPending => ProcessedAt is null;

    public static OutboxMessage Create(string type, string payload, DateTimeOffset now) =>
        new(Guid.NewGuid(), type, payload, now);

    /// <summary>Leases the message to a worker until <paramref name="lockedUntil"/>.</summary>
    public void Claim(string claimToken, DateTimeOffset lockedUntil)
    {
        LockedBy = claimToken;
        LockedUntil = lockedUntil;
    }

    public void MarkProcessed(DateTimeOffset now)
    {
        ProcessedAt = now;
        NextAttemptAt = null;
        LastError = null;
        ReleaseClaim();
    }

    public void MarkFailed(string error, DateTimeOffset nextAttemptAt)
    {
        AttemptCount++;
        LastError = error.Length > LastErrorMaxLength ? error[..LastErrorMaxLength] : error;
        NextAttemptAt = nextAttemptAt;
        ReleaseClaim();
    }

    private void ReleaseClaim()
    {
        LockedBy = null;
        LockedUntil = null;
    }
}
