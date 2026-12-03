using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MiniWallet.Observability;
using Users.Application.Abstractions;
using Users.Application.Outbox;
using Users.Infrastructure.Persistence;

namespace Users.Infrastructure.Outbox;

/// <summary>
/// Claims pending outbox messages with a single atomic statement, publishes them
/// and records the outcome. Safe to run in several worker instances concurrently:
/// each pass claims a disjoint batch, and completions are validated against the
/// claim token so a worker that lost its lease cannot overwrite another's state.
/// </summary>
public sealed class OutboxProcessor(
    UsersDbContext db,
    IEventPublisher publisher,
    OutboxOptions options,
    TimeProvider timeProvider,
    ILogger<OutboxProcessor> logger) : IOutboxProcessor
{
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Single-statement claim: the UPDATE acquires update locks on candidate rows,
    /// skips rows locked by another writer (READPAST) and stamps LockedBy/LockedUntil
    /// before returning them. Autocommit means the claim is committed immediately and
    /// no transaction is held while publishing.
    /// </summary>
    private const string ClaimSql = """
        UPDATE TOP (@BatchSize) dbo.OutboxMessages WITH (UPDLOCK, READPAST, ROWLOCK)
        SET LockedBy = @ClaimToken,
            LockedUntil = @LockedUntil
        OUTPUT inserted.Id, inserted.Type, inserted.Payload, inserted.AttemptCount
        WHERE ProcessedAt IS NULL
          AND (NextAttemptAt IS NULL OR NextAttemptAt <= @Now)
          AND (LockedUntil IS NULL OR LockedUntil <= @Now);
        """;

    public async Task<int> ProcessPendingAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var claimToken = $"{options.WorkerId}:{Guid.NewGuid():N}";

        var claimed = await ClaimAsync(now, claimToken, cancellationToken);
        if (claimed.Count == 0)
        {
            return 0;
        }

        logger.LogInformation(
            "Outbox claimed {MessageCount} message(s): {MessageIds}",
            claimed.Count,
            claimed.Select(message => message.Id).ToArray());

        var published = 0;

        foreach (var message in claimed)
        {
            // The outbox message id is also the Service Bus message id, so using it as the correlation
            // id makes the API "event saved" log, this publish and the wallet consumption searchable.
            using var correlation = logger.BeginScope(new Dictionary<string, object>
            {
                ["MessageId"] = message.Id,
                ["EventType"] = message.Type,
                ["CorrelationId"] = message.Id.ToString()
            });

            try
            {
                await publisher.PublishAsync(message.Id, message.Type, message.Payload, cancellationToken);

                if (await CompleteAsync(message.Id, claimToken, timeProvider.GetUtcNow(), cancellationToken))
                {
                    published++;

                    logger.LogInformation(
                        "Outbox message {MessageId} ({EventType}) published and marked processed",
                        message.Id,
                        message.Type);
                }
                else
                {
                    // The lease expired and another worker reclaimed the message; it owns the state now.
                    logger.LogWarning(
                        "Claim on outbox message {MessageId} was lost before completion; leaving state untouched",
                        message.Id);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                var nextAttempt = timeProvider.GetUtcNow() + Backoff(message.AttemptCount);

                if (await FailAsync(message.Id, claimToken, nextAttempt, exception.Message, cancellationToken))
                {
                    logger.LogError(
                        exception,
                        "Failed to publish outbox message {MessageId} ({EventType}); attempt {Attempt}. Next attempt after {NextAttempt}",
                        message.Id,
                        message.Type,
                        message.AttemptCount + 1,
                        nextAttempt);
                }
                else
                {
                    logger.LogWarning(
                        "Failed to publish outbox message {MessageId} after losing its claim; retry state left to the current owner",
                        message.Id);
                }
            }
        }

        return published;
    }

    private async Task<IReadOnlyList<ClaimedMessage>> ClaimAsync(
        DateTimeOffset now,
        string claimToken,
        CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            var connection = db.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            command.CommandText = ClaimSql;
            AddParameter(command, "@BatchSize", DbType.Int32, Math.Max(1, options.BatchSize));
            AddParameter(command, "@ClaimToken", DbType.String, claimToken);
            AddParameter(command, "@LockedUntil", DbType.DateTimeOffset, now.AddSeconds(Math.Max(1, options.LeaseSeconds)));
            AddParameter(command, "@Now", DbType.DateTimeOffset, now);

            var claimed = new List<ClaimedMessage>();

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                claimed.Add(new ClaimedMessage(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt32(3)));
            }

            return claimed;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>Completes the message only if this worker still owns the claim.</summary>
    private async Task<bool> CompleteAsync(
        Guid messageId,
        string claimToken,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var updated = await db.OutboxMessages
            .Where(message => message.Id == messageId &&
                              message.LockedBy == claimToken &&
                              message.ProcessedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(message => message.ProcessedAt, now)
                    .SetProperty(message => message.NextAttemptAt, (DateTimeOffset?)null)
                    .SetProperty(message => message.LastError, (string?)null)
                    .SetProperty(message => message.LockedBy, (string?)null)
                    .SetProperty(message => message.LockedUntil, (DateTimeOffset?)null),
                cancellationToken);

        return updated == 1;
    }

    /// <summary>Schedules the retry and releases the claim, only if this worker still owns it.</summary>
    private async Task<bool> FailAsync(
        Guid messageId,
        string claimToken,
        DateTimeOffset nextAttemptAt,
        string error,
        CancellationToken cancellationToken)
    {
        var truncatedError = error.Length > OutboxMessage.LastErrorMaxLength
            ? error[..OutboxMessage.LastErrorMaxLength]
            : error;

        var updated = await db.OutboxMessages
            .Where(message => message.Id == messageId &&
                              message.LockedBy == claimToken &&
                              message.ProcessedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(message => message.AttemptCount, message => message.AttemptCount + 1)
                    .SetProperty(message => message.LastError, truncatedError)
                    .SetProperty(message => message.NextAttemptAt, nextAttemptAt)
                    .SetProperty(message => message.LockedBy, (string?)null)
                    .SetProperty(message => message.LockedUntil, (DateTimeOffset?)null),
                cancellationToken);

        return updated == 1;
    }

    private static void AddParameter(DbCommand command, string name, DbType type, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    /// <summary>Exponential backoff based on the attempt count before this failure.</summary>
    internal static TimeSpan Backoff(int attemptCount) =>
        TimeSpan.FromSeconds(Math.Min(Math.Pow(2, Math.Min(attemptCount, 6)), MaxBackoff.TotalSeconds));

    private sealed record ClaimedMessage(Guid Id, string Type, string Payload, int AttemptCount);
}