using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Users.Application.Abstractions;
using Users.Application.Outbox;
using Users.Application.Players;
using Users.Infrastructure.Outbox;
using Users.Infrastructure.Persistence;
using Users.Tests.TestSupport;

namespace Users.Tests.Infrastructure;

/// <summary>
/// Exercises the claim/publish/complete lifecycle against a real SQL Server, since
/// the atomic claim depends on locking hints that an in-memory provider cannot emulate.
/// </summary>
[Collection(UsersDatabaseCollection.Name)]
public sealed class OutboxProcessorTests(UsersDatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private const int LeaseSeconds = 30;

    [SqlServerFact]
    public async Task SingleWorker_ClaimsAndPublishesPendingMessages()
    {
        await fixture.ResetOutboxAsync();
        var seeded = await SeedAsync(3);
        var publisher = new RecordingEventPublisher();
        var clock = new MutableTimeProvider(Now);
        await using var db = fixture.CreateContext();

        var published = await ProcessAsync(db, publisher, clock);

        Assert.Equal(3, published);
        Assert.Equal(3, publisher.Published.Select(entry => entry.MessageId).Distinct().Count());
        foreach (var message in seeded)
        {
            var stored = await ReadAsync(message.Id);
            Assert.NotNull(stored.ProcessedAt);
            Assert.Null(stored.LockedBy);
            Assert.Null(stored.LockedUntil);
        }
    }

    [SqlServerFact]
    public async Task ActiveLease_IsSkipped()
    {
        await fixture.ResetOutboxAsync();
        var message = await SeedAsync(message => message.Claim("other-worker:token", Now.AddMinutes(5)));
        var publisher = new RecordingEventPublisher();
        var clock = new MutableTimeProvider(Now);
        await using var db = fixture.CreateContext();

        var published = await ProcessAsync(db, publisher, clock);

        Assert.Equal(0, published);
        Assert.Empty(publisher.Published);
        var stored = await ReadAsync(message.Id);
        Assert.Null(stored.ProcessedAt);
        Assert.Equal("other-worker:token", stored.LockedBy);
    }

    [SqlServerFact]
    public async Task ExpiredLease_IsReclaimed()
    {
        await fixture.ResetOutboxAsync();
        var message = await SeedAsync(message => message.Claim("dead-worker:token", Now.AddMinutes(-1)));
        var publisher = new RecordingEventPublisher();
        var clock = new MutableTimeProvider(Now);
        await using var db = fixture.CreateContext();

        var published = await ProcessAsync(db, publisher, clock);

        Assert.Equal(1, published);
        Assert.Equal(message.Id, Assert.Single(publisher.Published).MessageId);
        var stored = await ReadAsync(message.Id);
        Assert.NotNull(stored.ProcessedAt);
        Assert.Null(stored.LockedBy);
    }

    [SqlServerFact]
    public async Task MessageWithFutureNextAttempt_IsNotClaimed()
    {
        await fixture.ResetOutboxAsync();
        var message = await SeedAsync(candidate => candidate.MarkFailed("previous failure", Now.AddMinutes(5)));
        var publisher = new RecordingEventPublisher();
        var clock = new MutableTimeProvider(Now);
        await using var db = fixture.CreateContext();

        var published = await ProcessAsync(db, publisher, clock);

        Assert.Equal(0, published);
        Assert.Empty(publisher.Published);
        Assert.Null((await ReadAsync(message.Id)).ProcessedAt);
    }

    [SqlServerFact]
    public async Task SuccessfulPublish_SetsProcessedAtAndClearsClaim()
    {
        await fixture.ResetOutboxAsync();
        var message = await SeedAsync();
        var publisher = new RecordingEventPublisher();
        var clock = new MutableTimeProvider(Now);
        await using var db = fixture.CreateContext();

        await ProcessAsync(db, publisher, clock);

        var stored = await ReadAsync(message.Id);
        Assert.Equal(Now, stored.ProcessedAt);
        Assert.Null(stored.LockedBy);
        Assert.Null(stored.LockedUntil);
        Assert.Null(stored.NextAttemptAt);
        Assert.Null(stored.LastError);
        Assert.Equal(PlayerRegisteredEvent.EventType, Assert.Single(publisher.Published).EventType);
    }

    [SqlServerFact]
    public async Task FailedPublish_RecordsRetryAndReleasesClaim()
    {
        await fixture.ResetOutboxAsync();
        var message = await SeedAsync();
        var publisher = new RecordingEventPublisher { FailWith = new InvalidOperationException("broker unavailable") };
        var clock = new MutableTimeProvider(Now);
        await using var db = fixture.CreateContext();

        var published = await ProcessAsync(db, publisher, clock);

        Assert.Equal(0, published);
        var stored = await ReadAsync(message.Id);
        Assert.Null(stored.ProcessedAt);
        Assert.Equal(1, stored.AttemptCount);
        Assert.Contains("broker unavailable", stored.LastError);
        Assert.NotNull(stored.NextAttemptAt);
        Assert.True(stored.NextAttemptAt > Now);
        Assert.Null(stored.LockedBy);
        Assert.Null(stored.LockedUntil);
    }

    [SqlServerFact]
    public async Task FailedMessage_IsNotRetriedBeforeNextAttempt()
    {
        await fixture.ResetOutboxAsync();
        await SeedAsync();
        var failing = new RecordingEventPublisher { FailWith = new InvalidOperationException("boom") };
        var clock = new MutableTimeProvider(Now);
        await using var db = fixture.CreateContext();
        await ProcessAsync(db, failing, clock);

        var immediatePublisher = new RecordingEventPublisher();
        var immediate = await ProcessAsync(db, immediatePublisher, clock);

        Assert.Equal(0, immediate);
        Assert.Empty(immediatePublisher.Published);

        clock.UtcNow = clock.UtcNow.AddMinutes(5);
        var afterBackoff = await ProcessAsync(db, new RecordingEventPublisher(), clock);

        Assert.Equal(1, afterBackoff);
    }

    [SqlServerFact]
    public async Task CrashedWorkerClaim_IsReclaimedAfterLeaseExpiry()
    {
        await fixture.ResetOutboxAsync();
        // State left behind by a worker that claimed the message and then crashed.
        var message = await SeedAsync(candidate => candidate.Claim("crashed-worker:token", Now.AddSeconds(LeaseSeconds)));
        var publisher = new RecordingEventPublisher();
        var clock = new MutableTimeProvider(Now.AddSeconds(LeaseSeconds - 1));
        await using var db = fixture.CreateContext();

        var beforeExpiry = await ProcessAsync(db, publisher, clock);
        clock.UtcNow = Now.AddSeconds(LeaseSeconds + 1);
        var afterExpiry = await ProcessAsync(db, publisher, clock);

        Assert.Equal(0, beforeExpiry);
        Assert.Equal(1, afterExpiry);
        var stored = await ReadAsync(message.Id);
        Assert.NotNull(stored.ProcessedAt);
        Assert.Null(stored.LockedBy);
    }

    [SqlServerFact]
    public async Task StaleWorker_CannotCompleteAfterAnotherWorkerReclaimed()
    {
        await fixture.ResetOutboxAsync();
        var message = await SeedAsync();

        var workerA = new BlockingEventPublisher();
        var clockA = new MutableTimeProvider(Now);
        await using var dbA = fixture.CreateContext();

        var runA = ProcessAsync(dbA, workerA, clockA, workerId: "worker-a");
        await WaitForStartAsync(workerA);

        var ownerOfClaim = (await ReadAsync(message.Id)).LockedBy;
        Assert.StartsWith("worker-a:", ownerOfClaim);

        var workerB = new BlockingEventPublisher();
        var clockB = new MutableTimeProvider(Now.AddSeconds(LeaseSeconds + 1));
        await using var dbB = fixture.CreateContext();

        var runB = ProcessAsync(dbB, workerB, clockB, workerId: "worker-b");
        await WaitForStartAsync(workerB);
        Assert.StartsWith("worker-b:", (await ReadAsync(message.Id)).LockedBy);

        // Worker A finished publishing late and tries to complete a message it no longer owns.
        workerA.Release();
        var publishedByA = await runA;

        var afterStaleCompletion = await ReadAsync(message.Id);
        Assert.Equal(0, publishedByA);
        Assert.Null(afterStaleCompletion.ProcessedAt);
        Assert.StartsWith("worker-b:", afterStaleCompletion.LockedBy);

        workerB.Release();
        var publishedByB = await runB;

        var completed = await ReadAsync(message.Id);
        Assert.Equal(1, publishedByB);
        Assert.NotNull(completed.ProcessedAt);
        Assert.Null(completed.LockedBy);
    }

    private static async Task WaitForStartAsync(BlockingEventPublisher publisher)
    {
        var started = await Task.WhenAny(publisher.Started, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(publisher.Started, started);
    }

    private Task<int> ProcessAsync(
        UsersDbContext db,
        IEventPublisher publisher,
        TimeProvider clock,
        string workerId = "worker-a")
    {
        var options = new OutboxOptions
        {
            BatchSize = 20,
            LeaseSeconds = LeaseSeconds,
            WorkerId = workerId
        };

        return new OutboxProcessor(db, publisher, options, clock, NullLogger<OutboxProcessor>.Instance)
            .ProcessPendingAsync(CancellationToken.None);
    }

    private async Task<OutboxMessage> SeedAsync(Action<OutboxMessage>? configure = null)
    {
        var seeded = await SeedAsync(1, configure);
        return seeded[0];
    }

    private async Task<List<OutboxMessage>> SeedAsync(int count, Action<OutboxMessage>? configure = null)
    {
        await using var db = fixture.CreateContext();
        var messages = new List<OutboxMessage>();

        for (var index = 0; index < count; index++)
        {
            var message = OutboxMessage.Create(
                PlayerRegisteredEvent.EventType,
                $$"""{"playerId":"{{Guid.NewGuid()}}"}""",
                Now);
            configure?.Invoke(message);
            messages.Add(message);
        }

        db.OutboxMessages.AddRange(messages);
        await db.SaveChangesAsync();
        return messages;
    }

    private async Task<OutboxMessage> ReadAsync(Guid id)
    {
        await using var db = fixture.CreateContext();
        return await db.OutboxMessages.AsNoTracking().SingleAsync(message => message.Id == id);
    }
}