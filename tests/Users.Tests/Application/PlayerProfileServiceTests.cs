using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Users.Application.Common;
using Users.Application.Players;
using Users.Tests.TestSupport;

namespace Users.Tests.Application;

public sealed class PlayerProfileServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CreateAsync_PersistsProfileAndOutboxEventTogether()
    {
        await using var db = TestUsersDbContext.Create();
        var service = new PlayerProfileService(db, new MutableTimeProvider(Now));

        var result = await service.CreateAsync("subject-1", new CreatePlayerProfileRequest("Jane", "jane@example.com"), default);

        Assert.True(result.IsSuccess);
        Assert.Equal("Jane", result.Value!.DisplayName);

        var player = await db.Players.SingleAsync();
        var outboxMessage = await db.OutboxMessages.SingleAsync();
        Assert.Equal(player.Id, result.Value.Id);
        Assert.Equal(PlayerRegisteredEvent.EventType, outboxMessage.Type);
        Assert.Null(outboxMessage.ProcessedAt);
        Assert.Equal(0, outboxMessage.AttemptCount);

        var payload = JsonSerializer.Deserialize<PlayerRegisteredEvent>(outboxMessage.Payload)!;
        Assert.Equal(player.Id, payload.PlayerId);
        Assert.Equal("subject-1", payload.SubjectId);
        Assert.Equal("jane@example.com", payload.Email);
    }

    [Fact]
    public async Task CreateAsync_WhenProfileAlreadyExists_ReturnsConflictAndAddsNoEvent()
    {
        await using var db = TestUsersDbContext.Create();
        var service = new PlayerProfileService(db, new MutableTimeProvider(Now));
        await service.CreateAsync("subject-1", new CreatePlayerProfileRequest("Jane", "jane@example.com"), default);

        var result = await service.CreateAsync("subject-1", new CreatePlayerProfileRequest("Jane", "jane@example.com"), default);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal(1, await db.Players.CountAsync());
        Assert.Equal(1, await db.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task GetBySubjectAsync_ReturnsProfile()
    {
        await using var db = TestUsersDbContext.Create();
        var service = new PlayerProfileService(db, new MutableTimeProvider(Now));
        var created = await service.CreateAsync("subject-1", new CreatePlayerProfileRequest("Jane", "jane@example.com"), default);

        var result = await service.GetBySubjectAsync("subject-1", default);

        Assert.True(result.IsSuccess);
        Assert.Equal(created.Value!.Id, result.Value!.Id);
    }

    [Fact]
    public async Task GetBySubjectAsync_WhenMissing_ReturnsNotFound()
    {
        await using var db = TestUsersDbContext.Create();
        var service = new PlayerProfileService(db, new MutableTimeProvider(Now));

        var result = await service.GetBySubjectAsync("unknown", default);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsAnyProfile()
    {
        await using var db = TestUsersDbContext.Create();
        var service = new PlayerProfileService(db, new MutableTimeProvider(Now));
        var created = await service.CreateAsync("subject-1", new CreatePlayerProfileRequest("Jane", "jane@example.com"), default);

        var result = await service.GetByIdAsync(created.Value!.Id, default);

        Assert.True(result.IsSuccess);
        Assert.Equal("subject-1", (await db.Players.SingleAsync()).SubjectId);
        Assert.Equal(created.Value.Id, result.Value!.Id);
    }

    [Fact]
    public async Task UpdateBySubjectAsync_UpdatesOwnProfile()
    {
        await using var db = TestUsersDbContext.Create();
        var clock = new MutableTimeProvider(Now);
        var service = new PlayerProfileService(db, clock);
        await service.CreateAsync("subject-1", new CreatePlayerProfileRequest("Jane", "jane@example.com"), default);
        clock.UtcNow = Now.AddHours(2);

        var result = await service.UpdateBySubjectAsync("subject-1", new UpdatePlayerProfileRequest("Jane Smith", "jane.smith@example.com"), default);

        Assert.True(result.IsSuccess);
        Assert.Equal("Jane Smith", result.Value!.DisplayName);
        Assert.Equal("jane.smith@example.com", result.Value.Email);
        Assert.Equal(Now.AddHours(2), result.Value.UpdatedAt);
        Assert.Equal(Now, result.Value.CreatedAt);
    }

    [Fact]
    public async Task UpdateByIdAsync_UpdatesProfileOwnedBySomeoneElse()
    {
        await using var db = TestUsersDbContext.Create();
        var service = new PlayerProfileService(db, new MutableTimeProvider(Now));
        var created = await service.CreateAsync("subject-1", new CreatePlayerProfileRequest("Jane", "jane@example.com"), default);

        var result = await service.UpdateByIdAsync(created.Value!.Id, new UpdatePlayerProfileRequest("Jane Admin-Edited", "jane@example.com"), default);

        Assert.True(result.IsSuccess);
        Assert.Equal("Jane Admin-Edited", result.Value!.DisplayName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateAsync_WhenProfileMissing_ReturnsNotFound(bool byId)
    {
        await using var db = TestUsersDbContext.Create();
        var service = new PlayerProfileService(db, new MutableTimeProvider(Now));
        var request = new UpdatePlayerProfileRequest("Jane", "jane@example.com");

        var result = byId
            ? await service.UpdateByIdAsync(Guid.NewGuid(), request, default)
            : await service.UpdateBySubjectAsync("missing", request, default);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
    }
}
