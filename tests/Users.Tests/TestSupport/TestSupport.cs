using Microsoft.EntityFrameworkCore;
using Users.Application.Abstractions;
using Users.Infrastructure.Persistence;

namespace Users.Tests.TestSupport;

internal static class TestUsersDbContext
{
    public static UsersDbContext Create() =>
        new(new DbContextOptionsBuilder<UsersDbContext>()
            .UseInMemoryDatabase($"users-tests-{Guid.NewGuid()}")
            .Options);
}

internal sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;

    public override DateTimeOffset GetUtcNow() => UtcNow;
}

internal sealed record PublishedEvent(Guid MessageId, string EventType, string Payload);

internal sealed class RecordingEventPublisher : IEventPublisher
{
    public List<PublishedEvent> Published { get; } = [];

    public Exception? FailWith { get; set; }

    public Task PublishAsync(Guid messageId, string eventType, string payload, CancellationToken cancellationToken)
    {
        if (FailWith is not null)
        {
            throw FailWith;
        }

        Published.Add(new PublishedEvent(messageId, eventType, payload));
        return Task.CompletedTask;
    }
}

/// <summary>
/// Publisher that signals once a publish has started and then waits, so a test can
/// simulate a worker that is still publishing while its lease expires.
/// </summary>
internal sealed class BlockingEventPublisher : IEventPublisher
{
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public List<PublishedEvent> Published { get; } = [];

    public Task Started => started.Task;

    public void Release() => release.TrySetResult();

    public async Task PublishAsync(Guid messageId, string eventType, string payload, CancellationToken cancellationToken)
    {
        started.TrySetResult();
        await release.Task.WaitAsync(cancellationToken);
        Published.Add(new PublishedEvent(messageId, eventType, payload));
    }
}
