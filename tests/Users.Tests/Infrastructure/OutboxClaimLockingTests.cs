using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Users.Application.Outbox;
using Users.Application.Players;
using Users.Infrastructure.Outbox;
using Users.Infrastructure.Persistence;
using Users.Tests.TestSupport;

namespace Users.Tests.Infrastructure;

/// <summary>
/// Verifies the SQL Server locking behaviour behind the claim. These tests hold real
/// locks in a competing transaction and run real concurrent claimers, so they fail if
/// the UPDLOCK/READPAST/ROWLOCK semantics are lost.
/// </summary>
[Collection(UsersDatabaseCollection.Name)]
public sealed class OutboxClaimLockingTests(UsersDatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [SqlServerFact]
    public async Task Claim_SkipsRowsLockedByAnotherTransaction_UntilItIsReleased()
    {
        await fixture.ResetOutboxAsync();
        var (locked, free) = await SeedPairAsync();

        await using var blocker = new SqlConnection(fixture.ConnectionString);
        await blocker.OpenAsync();
        await using var transaction = await blocker.BeginTransactionAsync();
        var sqlTransaction = (SqlTransaction)transaction;

        await using (var lockCommand = blocker.CreateCommand())
        {
            lockCommand.Transaction = sqlTransaction;
            // UPDLOCK keeps an exclusive-compatible update lock on the row until commit.
            lockCommand.CommandText =
                "SELECT COUNT(*) FROM dbo.OutboxMessages WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id;";
            lockCommand.Parameters.Add(new SqlParameter("@Id", SqlDbType.UniqueIdentifier) { Value = locked.Id });
            await lockCommand.ExecuteScalarAsync();
        }

        var publisher = new RecordingEventPublisher();
        var publishedWhileLocked = await ProcessAsync(publisher);

        Assert.Equal(1, publishedWhileLocked);
        Assert.Equal(free.Id, Assert.Single(publisher.Published).MessageId);
        var lockedRow = await ReadAsync(locked.Id);
        Assert.Null(lockedRow.LockedBy);
        Assert.Null(lockedRow.ProcessedAt);

        await transaction.RollbackAsync();
        await blocker.DisposeAsync();

        var publishedAfterRelease = await ProcessAsync(publisher);

        Assert.Equal(1, publishedAfterRelease);
        Assert.NotNull((await ReadAsync(locked.Id)).ProcessedAt);
        Assert.Equal(2, publisher.Published.Select(entry => entry.MessageId).Distinct().Count());
    }

    [SqlServerFact]
    public async Task ConcurrentWorkers_ClaimDisjointBatches()
    {
        await fixture.ResetOutboxAsync();
        await SeedAsync(25);

        var publishers = Enumerable.Range(0, 2).Select(_ => new RecordingEventPublisher()).ToArray();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var totals = await Task.WhenAll(
            publishers.Select((publisher, index) => ProcessAsync(publisher, workerId: $"worker-{index}", timeout.Token)));

        var publishedIds = publishers.SelectMany(publisher => publisher.Published).Select(entry => entry.MessageId).ToArray();
        Assert.Equal(25, totals.Sum());
        Assert.Equal(25, publishedIds.Distinct().Count());
    }

    [SqlServerFact]
    public async Task ConcurrentWorkers_PublishASingleMessageExactlyOnce()
    {
        await fixture.ResetOutboxAsync();
        var message = await SeedAsync(1);

        var publishers = Enumerable.Range(0, 4).Select(_ => new RecordingEventPublisher()).ToArray();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var totals = await Task.WhenAll(
            publishers.Select((publisher, index) => ProcessAsync(publisher, workerId: $"worker-{index}", timeout.Token)));

        Assert.Equal(1, totals.Sum());
        Assert.Equal(message[0].Id, Assert.Single(publishers.SelectMany(publisher => publisher.Published)).MessageId);
    }

    private async Task<int> ProcessAsync(
        RecordingEventPublisher publisher,
        string workerId = "worker-a",
        CancellationToken cancellationToken = default)
    {
        await using var db = fixture.CreateContext();
        var options = new OutboxOptions { BatchSize = 20, LeaseSeconds = 60, WorkerId = workerId };

        return await new OutboxProcessor(db, publisher, options, new MutableTimeProvider(Now), NullLogger<OutboxProcessor>.Instance)
            .ProcessPendingAsync(cancellationToken);
    }

    private async Task<(OutboxMessage Locked, OutboxMessage Free)> SeedPairAsync()
    {
        await using var db = fixture.CreateContext();
        var first = NewMessage();
        var second = NewMessage();
        db.OutboxMessages.AddRange(first, second);
        await db.SaveChangesAsync();
        return (first, second);
    }

    private async Task<List<OutboxMessage>> SeedAsync(int count)
    {
        await using var db = fixture.CreateContext();
        var messages = Enumerable.Range(0, count).Select(_ => NewMessage()).ToList();
        db.OutboxMessages.AddRange(messages);
        await db.SaveChangesAsync();
        return messages;
    }

    private static OutboxMessage NewMessage() =>
        OutboxMessage.Create(PlayerRegisteredEvent.EventType, """{"playerId":"seed"}""", Now);

    private async Task<OutboxMessage> ReadAsync(Guid id)
    {
        await using var db = fixture.CreateContext();
        return await db.OutboxMessages.AsNoTracking().SingleAsync(message => message.Id == id);
    }
}