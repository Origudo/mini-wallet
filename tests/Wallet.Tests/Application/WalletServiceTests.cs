using Microsoft.EntityFrameworkCore;
using Wallet.Application.Common;
using Wallet.Application.Wallets;
using Wallet.Domain.Common;
using Wallet.Domain.Wallets;
using Wallet.Infrastructure.Persistence;
using Wallet.Tests.TestSupport;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Tests.Application;

/// <summary>
/// Runs the BET/WIN workflows and the balance/history queries against a real SQL Server so the
/// transaction boundary, the row lock and the unique reference index are genuinely exercised.
/// </summary>
[Collection(WalletDatabaseCollection.Name)]
public sealed class WalletServiceTests(WalletDatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [SqlServerFact]
    public async Task Bet_DebitsWalletAndRecordsLedgerEntry()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m);

        var result = await BetAsync(player.SubjectId, 25.5m, "bet-1");

        Assert.True(result.IsSuccess);
        Assert.Equal(100m, result.Value!.BalanceBefore);
        Assert.Equal(74.5m, result.Value.BalanceAfter);
        Assert.Equal(-25.5m, result.Value.Amount);
        Assert.Equal(WalletTransactionType.Bet.Code, result.Value.Type);
        Assert.Equal(Currency.Usd.Code, result.Value.Currency);
        Assert.Equal("bet-1", result.Value.ReferenceId);
        Assert.Equal(player.PlayerId, result.Value.PlayerId);

        await using var db = fixture.CreateContext();
        var wallet = await UsdWalletAsync(db, player.PlayerId);
        Assert.Equal(74.5m, wallet.Balance);
        Assert.Equal(Now, wallet.UpdatedAt);

        var entry = Assert.Single(await db.WalletTransactions.ToListAsync());
        Assert.Equal(wallet.Id, entry.WalletId);
        Assert.Equal(WalletTransactionType.Bet, entry.Type);
        Assert.Equal(-25.5m, entry.Amount);
        Assert.Equal(entry.BalanceBefore + entry.Amount, entry.BalanceAfter);
    }

    [SqlServerFact]
    public async Task Bet_WithAnotherPlayersPlayerId_IsForbidden()
    {
        await fixture.ResetAsync();
        var owner = await SeedPlayerAsync(usdBalance: 100m);
        var other = await SeedPlayerAsync(usdBalance: 100m);

        // The caller authenticates as "owner" but names another player in the body.
        var result = await BetAsync(owner.SubjectId, 10m, "bet-identity", playerId: other.PlayerId);

        Assert.False(result.IsSuccess);
        Assert.Equal(WalletErrors.PlayerIdMismatch.Code, result.Error!.Code);
        Assert.Equal(ErrorType.Forbidden, result.Error.Type);

        await using var db = fixture.CreateContext();
        Assert.Equal(100m, (await UsdWalletAsync(db, owner.PlayerId)).Balance);
        Assert.Equal(100m, (await UsdWalletAsync(db, other.PlayerId)).Balance);
        Assert.Empty(await db.WalletTransactions.ToListAsync());
    }

    [SqlServerFact]
    public async Task Bet_WithOwnPlayerId_Succeeds()
    {
        await fixture.ResetAsync();
        var owner = await SeedPlayerAsync(usdBalance: 100m);

        var result = await BetAsync(owner.SubjectId, 10m, "bet-own-identity", playerId: owner.PlayerId);

        Assert.True(result.IsSuccess);
        Assert.Equal(owner.PlayerId, result.Value!.PlayerId);
        Assert.Equal(-10m, result.Value.Amount);

        await using var db = fixture.CreateContext();
        Assert.Equal(90m, (await UsdWalletAsync(db, owner.PlayerId)).Balance);
        Assert.Single(await db.WalletTransactions.ToListAsync());
    }

    [SqlServerFact]
    public async Task Bet_WithInsufficientBalance_ThrowsAndKeepsBalance()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 10m);

        await Assert.ThrowsAsync<DomainException>(() => BetAsync(player.SubjectId, 10.00000001m, "bet-over"));

        await using var db = fixture.CreateContext();
        Assert.Equal(10m, (await UsdWalletAsync(db, player.PlayerId)).Balance);
        Assert.Empty(await db.WalletTransactions.ToListAsync());
    }

    [SqlServerTheory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Bet_WithNonPositiveAmount_Throws(int amount)
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 10m);

        await Assert.ThrowsAsync<DomainException>(() => BetAsync(player.SubjectId, amount, "bet-bad"));

        await using var db = fixture.CreateContext();
        Assert.Equal(10m, (await UsdWalletAsync(db, player.PlayerId)).Balance);
    }

    [SqlServerFact]
    public async Task Bet_WithMoreThanEightDecimals_Throws()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 10m);

        await Assert.ThrowsAsync<DomainException>(() => BetAsync(player.SubjectId, 0.000000001m, "bet-precision"));

        await using var db = fixture.CreateContext();
        Assert.Equal(10m, (await UsdWalletAsync(db, player.PlayerId)).Balance);
    }

    [SqlServerFact]
    public async Task Bet_ForUnknownSubject_ReturnsNotFound()
    {
        await fixture.ResetAsync();

        var result = await BetAsync("unknown-subject", 10m, "bet-missing");

        Assert.False(result.IsSuccess);
        Assert.Equal(WalletErrors.WalletNotFound.Code, result.Error!.Code);
        Assert.Equal(ErrorType.NotFound, result.Error.Type);

        await using var db = fixture.CreateContext();
        Assert.Empty(await db.WalletTransactions.ToListAsync());
    }

    [SqlServerFact]
    public async Task Bet_WithUnsupportedCurrency_Throws()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 10m);

        await Assert.ThrowsAsync<DomainException>(() => BetAsync(player.SubjectId, 10m, "bet-jpy", currency: "JPY"));
    }

    [SqlServerFact]
    public async Task Bet_WithoutReference_ReturnsBadRequest()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 10m);

        var result = await BetAsync(player.SubjectId, 10m, "  ");

        Assert.False(result.IsSuccess);
        Assert.Equal(WalletErrors.ReferenceRequired.Code, result.Error!.Code);
    }

    [SqlServerFact]
    public async Task Bet_WithDuplicateReference_ReturnsConflictAndAppliesOnce()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m);

        var first = await BetAsync(player.SubjectId, 25m, "shared-bet");
        var second = await BetAsync(player.SubjectId, 25m, "shared-bet");

        Assert.True(first.IsSuccess);
        Assert.False(second.IsSuccess);
        Assert.Equal(WalletErrors.DuplicateBetReference.Code, second.Error!.Code);
        Assert.Equal(ErrorType.Conflict, second.Error.Type);

        await using var db = fixture.CreateContext();
        Assert.Equal(75m, (await UsdWalletAsync(db, player.PlayerId)).Balance);

        var entry = Assert.Single(await db.WalletTransactions.ToListAsync());
        Assert.Equal(-25m, entry.Amount);
    }

    [SqlServerFact]
    public async Task Bet_WhenSavingFails_RollsBackBalanceAndLedger()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m);

        await using var realDb = fixture.CreateContext();
        var service = new WalletService(new FailingSaveWalletDbContext(realDb), new MutableTimeProvider(Now));

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            service.PlaceBetAsync(player.SubjectId, Request("BET", 25m, "bet-fail"), default));

        await using var db = fixture.CreateContext();
        Assert.Equal(100m, (await UsdWalletAsync(db, player.PlayerId)).Balance);
        Assert.Empty(await db.WalletTransactions.ToListAsync());
    }

    [SqlServerFact]
    public async Task Win_CreditsWalletForTheReferencedBetAndRecordsLedgerEntry()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m);
        await BetAsync(player.SubjectId, 20m, "bet-win");

        var result = await WinAsync(player.PlayerId, 50m, "bet-win");

        Assert.True(result.IsSuccess);
        Assert.Equal(80m, result.Value!.BalanceBefore);
        Assert.Equal(130m, result.Value.BalanceAfter);
        Assert.Equal(50m, result.Value.Amount);
        Assert.Equal(WalletTransactionType.Win.Code, result.Value.Type);
        Assert.Equal("bet-win", result.Value.ReferenceId);

        await using var db = fixture.CreateContext();
        Assert.Equal(130m, (await UsdWalletAsync(db, player.PlayerId)).Balance);

        var ledger = await db.WalletTransactions.ToListAsync();
        Assert.Equal(2, ledger.Count);
        Assert.Equal(-20m, ledger.Single(entry => entry.Type == WalletTransactionType.Bet).Amount);
        Assert.Equal(50m, ledger.Single(entry => entry.Type == WalletTransactionType.Win).Amount);
        Assert.All(ledger, entry => Assert.Equal(entry.BalanceBefore + entry.Amount, entry.BalanceAfter));
    }

    [SqlServerFact]
    public async Task Win_ForNonexistentBet_ReturnsNotFound()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m);

        var result = await WinAsync(player.PlayerId, 50m, "bet-unknown");

        Assert.False(result.IsSuccess);
        Assert.Equal(WalletErrors.BetNotFound.Code, result.Error!.Code);
        Assert.Equal(ErrorType.NotFound, result.Error.Type);

        await using var db = fixture.CreateContext();
        Assert.Equal(100m, (await UsdWalletAsync(db, player.PlayerId)).Balance);
        Assert.Empty(await db.WalletTransactions.ToListAsync());
    }

    [SqlServerFact]
    public async Task Win_ForAnotherPlayersBet_ReturnsBadRequest()
    {
        await fixture.ResetAsync();
        var owner = await SeedPlayerAsync(usdBalance: 100m);
        var other = await SeedPlayerAsync(usdBalance: 100m);
        await BetAsync(owner.SubjectId, 20m, "bet-owned");

        var result = await WinAsync(other.PlayerId, 50m, "bet-owned");

        Assert.False(result.IsSuccess);
        Assert.Equal(WalletErrors.BetNotOwned.Code, result.Error!.Code);

        await using var db = fixture.CreateContext();
        Assert.Equal(100m, (await UsdWalletAsync(db, other.PlayerId)).Balance);
        Assert.Equal(80m, (await UsdWalletAsync(db, owner.PlayerId)).Balance);
    }

    [SqlServerFact]
    public async Task Win_WithMismatchedCurrency_ReturnsBadRequest()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m, btcBalance: 1m);
        await BetAsync(player.SubjectId, 0.5m, "bet-btc", currency: "BTC");

        var result = await WinAsync(player.PlayerId, 50m, "bet-btc", currency: "USD");

        Assert.False(result.IsSuccess);
        Assert.Equal(WalletErrors.BetCurrencyMismatch.Code, result.Error!.Code);
    }

    [SqlServerFact]
    public async Task Win_WhenBetAlreadySettled_ReturnsConflictAndCreditsOnce()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m);
        await BetAsync(player.SubjectId, 20m, "bet-settle");

        var first = await WinAsync(player.PlayerId, 50m, "bet-settle");
        var second = await WinAsync(player.PlayerId, 50m, "bet-settle");

        Assert.True(first.IsSuccess);
        Assert.False(second.IsSuccess);
        Assert.Equal(WalletErrors.BetAlreadySettled.Code, second.Error!.Code);
        Assert.Equal(ErrorType.Conflict, second.Error.Type);

        await using var db = fixture.CreateContext();
        Assert.Equal(130m, (await UsdWalletAsync(db, player.PlayerId)).Balance);
        Assert.Equal(2, await db.WalletTransactions.CountAsync());
    }

    [SqlServerFact]
    public async Task Win_WithoutPlayerId_ReturnsBadRequest()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m);

        await using var db = fixture.CreateContext();
        var result = await new WalletService(db, new MutableTimeProvider(Now))
            .RecordWinAsync(Guid.Empty, Request("WIN", 10m, "bet-x"), default);

        Assert.False(result.IsSuccess);
        Assert.Equal(WalletErrors.PlayerIdRequired.Code, result.Error!.Code);
    }

    [SqlServerFact]
    public async Task Win_WithNonPositiveAmount_Throws()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m);
        await BetAsync(player.SubjectId, 20m, "bet-zero-win");

        await Assert.ThrowsAsync<DomainException>(() => WinAsync(player.PlayerId, 0m, "bet-zero-win"));
    }

    [SqlServerFact]
    public async Task Win_WhenSavingFails_RollsBackBalanceAndLedger()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m);
        await BetAsync(player.SubjectId, 20m, "bet-win-fail");

        await using var realDb = fixture.CreateContext();
        var service = new WalletService(new FailingSaveWalletDbContext(realDb), new MutableTimeProvider(Now));

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            service.RecordWinAsync(player.PlayerId, Request("WIN", 50m, "bet-win-fail"), default));

        await using var db = fixture.CreateContext();
        Assert.Equal(80m, (await UsdWalletAsync(db, player.PlayerId)).Balance);
        Assert.Single(await db.WalletTransactions.ToListAsync());
    }

    [SqlServerFact]
    public async Task GetOwnWallets_ReturnsBalancesForTheTokenSubject()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 50m);

        await using var db = fixture.CreateContext();
        var result = await new WalletService(db, new MutableTimeProvider(Now))
            .GetOwnWalletsAsync(player.SubjectId, default);

        Assert.True(result.IsSuccess);
        var wallets = result.Value!;
        Assert.Equal(["BTC", "EUR", "USD"], wallets.Select(wallet => wallet.Currency));
        Assert.Equal(50m, wallets.Single(wallet => wallet.Currency == Currency.Usd.Code).Balance);
        Assert.All(wallets, wallet => Assert.Equal(player.PlayerId, wallet.PlayerId));
    }

    [SqlServerFact]
    public async Task GetOwnWallets_ForUnknownSubject_ReturnsNotFound()
    {
        await fixture.ResetAsync();

        await using var db = fixture.CreateContext();
        var result = await new WalletService(db, new MutableTimeProvider(Now))
            .GetOwnWalletsAsync("unknown-subject", default);

        Assert.False(result.IsSuccess);
        Assert.Equal(WalletErrors.WalletsNotFound.Code, result.Error!.Code);
    }

    [SqlServerFact]
    public async Task GetOwnTransactions_ReturnsTheTokenSubjectsHistory()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m);
        var clock = new MutableTimeProvider(Now);

        await using var db = fixture.CreateContext();
        var service = new WalletService(db, clock);

        await service.PlaceBetAsync(player.SubjectId, Request("BET", 25m, "own-bet"), default);
        clock.UtcNow = Now.AddMinutes(5);
        await service.RecordWinAsync(player.PlayerId, Request("WIN", 40m, "own-bet"), default);

        var result = await service.GetOwnTransactionsAsync(player.SubjectId, null, null, default);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value!.Count);
        Assert.Equal(WalletTransactionType.Win.Code, result.Value[0].Type);
        Assert.Equal(WalletTransactionType.Bet.Code, result.Value[1].Type);
        Assert.All(result.Value, entry => Assert.Equal(player.PlayerId, entry.PlayerId));
        Assert.All(result.Value, entry => Assert.Equal(Currency.Usd.Code, entry.Currency));
    }

    [SqlServerFact]
    public async Task GetOwnTransactions_ForUnknownSubject_ReturnsNotFound()
    {
        await fixture.ResetAsync();

        await using var db = fixture.CreateContext();
        var result = await new WalletService(db, new MutableTimeProvider(Now))
            .GetOwnTransactionsAsync("unknown-subject", null, null, default);

        Assert.False(result.IsSuccess);
        Assert.Equal(WalletErrors.WalletsNotFound.Code, result.Error!.Code);
    }

    [SqlServerFact]
    public async Task GetWallets_ForUnknownPlayer_ReturnsNotFound()
    {
        await fixture.ResetAsync();

        await using var db = fixture.CreateContext();
        var result = await new WalletService(db, new MutableTimeProvider(Now)).GetWalletsAsync(Guid.NewGuid(), default);

        Assert.False(result.IsSuccess);
        Assert.Equal(WalletErrors.WalletsNotFound.Code, result.Error!.Code);
    }

    [SqlServerFact]
    public async Task GetTransactions_ReturnsNewestFirstWithCurrencyAndBalances()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m);
        var clock = new MutableTimeProvider(Now);

        await using var db = fixture.CreateContext();
        var service = new WalletService(db, clock);

        await service.PlaceBetAsync(player.SubjectId, Request("BET", 100m, "bet-history"), default);
        clock.UtcNow = Now.AddMinutes(5);
        await service.RecordWinAsync(player.PlayerId, Request("WIN", 30m, "bet-history"), default);

        var result = await service.GetTransactionsAsync(player.PlayerId, null, null, default);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value!.Count);

        var win = result.Value[0];
        Assert.Equal("bet-history", win.ReferenceId);
        Assert.Equal(WalletTransactionType.Win.Code, win.Type);
        Assert.Equal(0m, win.BalanceBefore);
        Assert.Equal(30m, win.BalanceAfter);
        Assert.Equal(Currency.Usd.Code, win.Currency);
        Assert.Equal(Now.AddMinutes(5), win.CreatedAt);

        var bet = result.Value[1];
        Assert.Equal(WalletTransactionType.Bet.Code, bet.Type);
        Assert.Equal(100m, bet.BalanceBefore);
        Assert.Equal(0m, bet.BalanceAfter);
    }

    [SqlServerFact]
    public async Task GetTransactions_FilteredByCurrency_ReturnsOnlyThatWallet()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m, btcBalance: 1m);

        await using var db = fixture.CreateContext();
        var service = new WalletService(db, new MutableTimeProvider(Now));

        await service.PlaceBetAsync(player.SubjectId, Request("BET", 10m, "usd-bet"), default);
        await service.PlaceBetAsync(player.SubjectId, Request("BET", 0.5m, "btc-bet", "BTC"), default);

        var usd = await service.GetTransactionsAsync(player.PlayerId, "usd", null, default);

        Assert.True(usd.IsSuccess);
        var entry = Assert.Single(usd.Value!);
        Assert.Equal("usd-bet", entry.ReferenceId);
        Assert.Equal(Currency.Usd.Code, entry.Currency);
    }

    [SqlServerFact]
    public async Task GetTransactions_RespectsTakeLimit()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(usdBalance: 100m);
        var clock = new MutableTimeProvider(Now);

        await using var db = fixture.CreateContext();
        var service = new WalletService(db, clock);

        for (var index = 0; index < 3; index++)
        {
            clock.UtcNow = Now.AddMinutes(index);
            await service.PlaceBetAsync(player.SubjectId, Request("BET", 10m, $"bet-{index}"), default);
        }

        var result = await service.GetTransactionsAsync(player.PlayerId, null, 2, default);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value!.Count);
        Assert.Equal("bet-2", result.Value[0].ReferenceId);
        Assert.Equal("bet-1", result.Value[1].ReferenceId);
    }

    [SqlServerFact]
    public async Task GetTransactions_WithoutHistory_ReturnsEmptyList()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync();

        await using var db = fixture.CreateContext();
        var result = await new WalletService(db, new MutableTimeProvider(Now))
            .GetTransactionsAsync(player.PlayerId, null, null, default);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value!);
    }

    private async Task<SeededPlayer> SeedPlayerAsync(decimal usdBalance = 0m, decimal btcBalance = 0m)
    {
        var playerId = Guid.NewGuid();
        var subjectId = $"subject-{playerId:N}";

        await using var db = fixture.CreateContext();
        foreach (var currency in Currency.Supported)
        {
            var wallet = WalletAggregate.Create(playerId, subjectId, currency, Now);

            if (currency == Currency.Usd && usdBalance > 0m)
            {
                wallet.Credit(usdBalance, Now);
            }

            if (currency == Currency.Btc && btcBalance > 0m)
            {
                wallet.Credit(btcBalance, Now);
            }

            db.Wallets.Add(wallet);
        }

        await db.SaveChangesAsync();
        return new SeededPlayer(playerId, subjectId);
    }

    private async Task<Result<WalletTransactionResponse>> BetAsync(
        string subjectId,
        decimal amount,
        string referenceId,
        Guid? playerId = null,
        string? currency = null)
    {
        await using var db = fixture.CreateContext();
        var service = new WalletService(db, new MutableTimeProvider(Now));

        return await service.PlaceBetAsync(
            subjectId,
            Request("BET", amount, referenceId, currency) with { PlayerId = playerId },
            default);
    }

    private async Task<Result<WalletTransactionResponse>> WinAsync(
        Guid playerId,
        decimal amount,
        string referenceId,
        string? currency = null)
    {
        await using var db = fixture.CreateContext();
        var service = new WalletService(db, new MutableTimeProvider(Now));

        return await service.RecordWinAsync(playerId, Request("WIN", amount, referenceId, currency), default);
    }

    private static WalletTransactionRequest Request(
        string type,
        decimal amount,
        string referenceId,
        string? currency = null) =>
        new(type, currency ?? Currency.Usd.Code, amount, referenceId, null);

    private static async Task<WalletAggregate> UsdWalletAsync(WalletDbContext db, Guid playerId)
    {
        var wallets = await db.Wallets.Where(wallet => wallet.PlayerId == playerId).ToListAsync();
        return wallets.Single(wallet => wallet.Currency == Currency.Usd);
    }

    private sealed record SeededPlayer(Guid PlayerId, string SubjectId);
}
