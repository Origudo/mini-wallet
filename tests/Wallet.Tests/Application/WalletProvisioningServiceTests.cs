using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Wallet.Application.Abstractions;
using Wallet.Application.Provisioning;
using Wallet.Domain.Inbox;
using Wallet.Infrastructure.Persistence;
using Wallet.Tests.TestSupport;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Tests.Application;

/// <summary>
/// Runs the provisioning workflow against a real SQL Server so atomicity and the
/// unique-index based concurrency protection are genuinely exercised.
/// </summary>
[Collection(WalletDatabaseCollection.Name)]
public sealed class WalletProvisioningServiceTests(WalletDatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [SqlServerFact]
    public async Task Provision_NewPlayer_CreatesThreeWalletsWithZeroBalanceAndInbox()
    {
        await fixture.ResetAsync();
        var playerId = Guid.NewGuid();
        var messageId = Guid.NewGuid().ToString();

        var result = await ProvisionAsync(messageId, playerId);

        Assert.Equal(WalletProvisioningResult.Provisioned, result);

        await using var db = fixture.CreateContext();
        var wallets = await db.Wallets.Where(wallet => wallet.PlayerId == playerId).ToListAsync();
        Assert.Equal(3, wallets.Count);
        Assert.Equal(["BTC", "EUR", "USD"], wallets.Select(wallet => wallet.Currency.Code).Order());
        Assert.All(wallets, wallet => Assert.Equal(0m, wallet.Balance));
        Assert.All(wallets, wallet => Assert.Equal($"subject-{playerId:N}", wallet.SubjectId));

        var inbox = await db.InboxMessages.SingleAsync();
        Assert.Equal(messageId, inbox.MessageId);
        Assert.Equal(PlayerRegisteredIntegrationEvent.EventType, inbox.EventType);
    }

    [SqlServerFact]
    public async Task Provision_DuplicateMessage_DoesNotCreateAdditionalWallets()
    {
        await fixture.ResetAsync();
        var playerId = Guid.NewGuid();
        var messageId = Guid.NewGuid().ToString();
        await ProvisionAsync(messageId, playerId);

        var second = await ProvisionAsync(messageId, playerId);

        Assert.Equal(WalletProvisioningResult.Duplicate, second);
        await using var db = fixture.CreateContext();
        Assert.Equal(3, await db.Wallets.CountAsync());
        Assert.Equal(1, await db.InboxMessages.CountAsync());
    }

    [SqlServerFact]
    public async Task Provision_RedeliveryAfterCommit_DoesNotCreateDuplicateWallets()
    {
        await fixture.ResetAsync();
        var playerId = Guid.NewGuid();
        var messageId = Guid.NewGuid().ToString();
        await ProvisionAsync(messageId, playerId);

        // Two further deliveries of the same message (as after a crash before completion).
        await ProvisionAsync(messageId, playerId);
        await ProvisionAsync(messageId, playerId);

        await using var db = fixture.CreateContext();
        Assert.Equal(3, await db.Wallets.CountAsync(wallet => wallet.PlayerId == playerId));
        Assert.Equal(1, await db.InboxMessages.CountAsync());
    }

    [SqlServerFact]
    public async Task Provision_NewMessageForProvisionedPlayer_AddsOnlyInboxRecord()
    {
        await fixture.ResetAsync();
        var playerId = Guid.NewGuid();
        await ProvisionAsync(Guid.NewGuid().ToString(), playerId);

        var secondMessage = Guid.NewGuid().ToString();
        var result = await ProvisionAsync(secondMessage, playerId);

        Assert.Equal(WalletProvisioningResult.AlreadyProvisioned, result);
        await using var db = fixture.CreateContext();
        Assert.Equal(3, await db.Wallets.CountAsync());
        Assert.Contains(await db.InboxMessages.ToListAsync(), message => message.MessageId == secondMessage);
    }

    [SqlServerFact]
    public async Task Provision_WhenSavingFails_RollsBackWalletsAndInbox()
    {
        await fixture.ResetAsync();
        var playerId = Guid.NewGuid();
        var messageId = Guid.NewGuid().ToString();

        await using var realDb = fixture.CreateContext();
        var service = new WalletProvisioningService(
            new FailingSaveWalletDbContext(realDb),
            new MutableTimeProvider(Now));

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            service.ProvisionAsync(messageId, CreateEvent(playerId), CancellationToken.None));

        await using var db = fixture.CreateContext();
        Assert.Empty(await db.Wallets.ToListAsync());
        Assert.Empty(await db.InboxMessages.ToListAsync());
    }

    [SqlServerFact]
    public async Task Provision_WhenAnotherWorkerCommitsTheInboxFirst_RollsBackWalletsAndReportsDuplicate()
    {
        await fixture.ResetAsync();
        var playerId = Guid.NewGuid();
        var messageId = Guid.NewGuid().ToString();

        await using var db = fixture.CreateContext();
        var racing = new RacingWalletDbContext(db, async () =>
        {
            // Another worker commits the same message while this one is still working.
            await using var competitor = fixture.CreateContext();
            competitor.InboxMessages.Add(InboxMessage.Record(messageId, PlayerRegisteredIntegrationEvent.EventType, Now));
            await competitor.SaveChangesAsync();
        });

        var service = new WalletProvisioningService(racing, new MutableTimeProvider(Now));
        var result = await service.ProvisionAsync(messageId, CreateEvent(playerId), CancellationToken.None);

        Assert.Equal(WalletProvisioningResult.Duplicate, result);
        await using var verification = fixture.CreateContext();
        Assert.Empty(await verification.Wallets.ToListAsync());
        Assert.Equal(1, await verification.InboxMessages.CountAsync());
    }

    [SqlServerFact]
    public async Task Provision_WithInconsistentWalletSet_Throws()
    {
        await fixture.ResetAsync();
        var playerId = Guid.NewGuid();
        await using (var seed = fixture.CreateContext())
        {
            seed.Wallets.Add(WalletAggregate.Create(playerId, $"subject-{playerId:N}", Wallet.Domain.Wallets.Currency.Usd, Now));
            await seed.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<Wallet.Domain.Common.DomainException>(() =>
            ProvisionAsync(Guid.NewGuid().ToString(), playerId));

        await using var db = fixture.CreateContext();
        Assert.Empty(await db.InboxMessages.ToListAsync());
        Assert.Equal(1, await db.Wallets.CountAsync());
    }

    [SqlServerFact]
    public async Task Provision_TwoConcurrentWorkers_OnlyOneCreatesWallets()
    {
        await fixture.ResetAsync();
        var playerId = Guid.NewGuid();
        var messageId = Guid.NewGuid().ToString();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var results = await Task.WhenAll(
            ProvisionAsync(messageId, playerId, timeout.Token),
            ProvisionAsync(messageId, playerId, timeout.Token));

        Assert.Contains(WalletProvisioningResult.Provisioned, results);
        Assert.All(results, result => Assert.NotEqual(WalletProvisioningResult.AlreadyProvisioned, result));

        await using var db = fixture.CreateContext();
        Assert.Equal(3, await db.Wallets.CountAsync(wallet => wallet.PlayerId == playerId));
        Assert.Equal(1, await db.InboxMessages.CountAsync());
    }

    private async Task<WalletProvisioningResult> ProvisionAsync(string messageId, Guid playerId, CancellationToken cancellationToken = default)
    {
        await using var db = fixture.CreateContext();
        var service = new WalletProvisioningService(db, new MutableTimeProvider(Now));
        return await service.ProvisionAsync(messageId, CreateEvent(playerId), cancellationToken);
    }

    private static PlayerRegisteredIntegrationEvent CreateEvent(Guid playerId) =>
        new(playerId, $"subject-{playerId:N}", "Test Player", "player@example.com", Now);
}
