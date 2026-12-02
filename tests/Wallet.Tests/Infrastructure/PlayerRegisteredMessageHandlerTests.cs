using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Wallet.Application.Provisioning;
using Wallet.Domain.Inbox;
using Wallet.Tests.TestSupport;
using Wallet.Worker;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Tests.Infrastructure;

[Collection(WalletDatabaseCollection.Name)]
public sealed class PlayerRegisteredMessageHandlerTests(WalletDatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TryParse_ReadsTheUsersPayloadShape()
    {
        const string payload = """
            {"PlayerId":"4f3564b2-05f0-43f7-932e-7d9ebf58f858","SubjectId":"05ecb959","DisplayName":"Jane","Email":"jane@example.com","RegisteredAt":"2026-12-01T13:33:23.0137493+00:00"}
            """;

        Assert.True(PlayerRegisteredIntegrationEvent.TryParse(payload, out var registered));
        Assert.NotNull(registered);
        Assert.Equal(Guid.Parse("4f3564b2-05f0-43f7-932e-7d9ebf58f858"), registered.PlayerId);
        Assert.Equal("jane@example.com", registered.Email);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    public void TryParse_RejectsInvalidPayloads(string? payload) =>
        Assert.False(PlayerRegisteredIntegrationEvent.TryParse(payload, out _));

    [Fact]
    public async Task HandleAsync_WithoutMessageId_ReturnsInvalidPayload()
    {
        var result = await CreateHandler(new UnavailableWalletDbContext()).HandleAsync(null, Payload(Guid.NewGuid()), default);

        Assert.Equal(MessageHandlingOutcome.InvalidPayload, result.Outcome);
    }

    [Fact]
    public async Task HandleAsync_WithInvalidJson_ReturnsInvalidPayload()
    {
        var result = await CreateHandler(new UnavailableWalletDbContext()).HandleAsync(Guid.NewGuid().ToString(), "{ broken", default);

        Assert.Equal(MessageHandlingOutcome.InvalidPayload, result.Outcome);
    }

    [Fact]
    public async Task HandleAsync_WithoutPlayerId_ReturnsInvalidPayload()
    {
        var payload = JsonSerializer.Serialize(new { SubjectId = "s", DisplayName = "d", Email = "e@example.com" });

        var result = await CreateHandler(new UnavailableWalletDbContext()).HandleAsync(Guid.NewGuid().ToString(), payload, default);

        Assert.Equal(MessageHandlingOutcome.InvalidPayload, result.Outcome);
    }

    [Fact]
    public async Task HandleAsync_WithoutSubjectId_ReturnsInvalidPayload()
    {
        var payload = JsonSerializer.Serialize(new { PlayerId = Guid.NewGuid(), DisplayName = "d", Email = "e@example.com" });

        var result = await CreateHandler(new UnavailableWalletDbContext()).HandleAsync(Guid.NewGuid().ToString(), payload, default);

        Assert.Equal(MessageHandlingOutcome.InvalidPayload, result.Outcome);
    }

    [Fact]
    public async Task HandleAsync_WhenDatabaseIsUnavailable_ReturnsTransientFailure()
    {
        var result = await CreateHandler(new UnavailableWalletDbContext()).HandleAsync(Guid.NewGuid().ToString(), Payload(Guid.NewGuid()), default);

        Assert.Equal(MessageHandlingOutcome.TransientFailure, result.Outcome);
    }

    [SqlServerFact]
    public async Task HandleAsync_ValidEvent_ProcessesAndCreatesWallets()
    {
        await fixture.ResetAsync();
        var playerId = Guid.NewGuid();

        var result = await HandleAsync(Guid.NewGuid().ToString(), playerId);

        Assert.Equal(MessageHandlingOutcome.Processed, result.Outcome);
        await using var db = fixture.CreateContext();
        Assert.Equal(3, await db.Wallets.CountAsync());
    }

    [SqlServerFact]
    public async Task HandleAsync_DuplicateDelivery_ReturnsDuplicateWithoutNewWallets()
    {
        await fixture.ResetAsync();
        var playerId = Guid.NewGuid();
        var messageId = Guid.NewGuid().ToString();
        await HandleAsync(messageId, playerId);

        var duplicate = await HandleAsync(messageId, playerId);

        Assert.Equal(MessageHandlingOutcome.Duplicate, duplicate.Outcome);
        await using var db = fixture.CreateContext();
        Assert.Equal(3, await db.Wallets.CountAsync());
        Assert.Equal(1, await db.InboxMessages.CountAsync());
    }

    [SqlServerFact]
    public async Task HandleAsync_InconsistentWalletSet_ReturnsInvalidPayload()
    {
        await fixture.ResetAsync();
        var playerId = Guid.NewGuid();
        await using (var seed = fixture.CreateContext())
        {
            seed.Wallets.Add(WalletAggregate.Create(playerId, $"subject-{playerId:N}", Wallet.Domain.Wallets.Currency.Btc, Now));
            await seed.SaveChangesAsync();
        }

        var result = await HandleAsync(Guid.NewGuid().ToString(), playerId);

        Assert.Equal(MessageHandlingOutcome.InvalidPayload, result.Outcome);
        await using var db = fixture.CreateContext();
        Assert.Empty(await db.InboxMessages.ToListAsync());
    }

    private async Task<MessageHandlingResult> HandleAsync(string messageId, Guid playerId)
    {
        await using var db = fixture.CreateContext();
        return await CreateHandler(db).HandleAsync(messageId, Payload(playerId), CancellationToken.None);
    }

    private static PlayerRegisteredMessageHandler CreateHandler(Wallet.Application.Abstractions.IWalletDbContext db) =>
        new(new WalletProvisioningService(db, new MutableTimeProvider(Now)), NullLogger<PlayerRegisteredMessageHandler>.Instance);

    private static string Payload(Guid playerId) =>
        JsonSerializer.Serialize(new PlayerRegisteredIntegrationEvent(
            playerId,
            $"subject-{playerId:N}",
            "Test Player",
            "player@example.com",
            Now));
}
