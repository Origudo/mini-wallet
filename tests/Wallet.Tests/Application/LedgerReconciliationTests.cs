using Microsoft.EntityFrameworkCore;
using Wallet.Application.Wallets;
using Wallet.Domain.Common;
using Wallet.Domain.Wallets;
using Wallet.Infrastructure.Persistence;
using Wallet.Tests.TestSupport;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Tests.Application;

/// <summary>
/// Verifies that the signed ledger reconciles with the stored wallet balance:
/// every entry satisfies BalanceAfter = BalanceBefore + Amount, and
/// CurrentBalance = OpeningBalance + SUM(Amount). Runs against a real SQL Server.
/// </summary>
[Collection(WalletDatabaseCollection.Name)]
public sealed class LedgerReconciliationTests(WalletDatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [SqlServerFact]
    public async Task MixedBetsAndWins_ReconcileAgainstOpeningBalance()
    {
        await fixture.ResetAsync();
        const decimal openingBalance = 100m;
        var player = await SeedPlayerAsync(openingBalance);
        var clock = new MutableTimeProvider(Now);

        await using var db = fixture.CreateContext();
        var service = new WalletService(db, clock);

        var bet = await service.PlaceBetAsync(player.SubjectId, Request("BET", 25m, "bet-1"), default);
        clock.UtcNow = Now.AddMinutes(1);
        var win = await service.RecordWinAsync(player.PlayerId, Request("WIN", 40m, "bet-1"), default);
        clock.UtcNow = Now.AddMinutes(2);
        var secondBet = await service.PlaceBetAsync(player.SubjectId, Request("BET", 10m, "bet-2"), default);

        Assert.True(bet.IsSuccess);
        Assert.True(win.IsSuccess);
        Assert.True(secondBet.IsSuccess);
        Assert.Equal(-25m, bet.Value!.Amount);
        Assert.Equal(40m, win.Value!.Amount);
        Assert.Equal(-10m, secondBet.Value!.Amount);

        var wallet = await UsdWalletAsync(db, player.PlayerId);
        var ledger = await LedgerAsync(db, wallet.Id);

        Assert.Equal(105m, wallet.Balance);
        Assert.Equal(3, ledger.Count);
        Assert.All(ledger, entry => Assert.Equal(entry.BalanceBefore + entry.Amount, entry.BalanceAfter));
        Assert.Equal(openingBalance + ledger.Sum(entry => entry.Amount), wallet.Balance);
        Assert.All(ledger.Where(entry => entry.Type == WalletTransactionType.Bet), entry => Assert.True(entry.Amount < 0m));
        Assert.All(ledger.Where(entry => entry.Type == WalletTransactionType.Win), entry => Assert.True(entry.Amount > 0m));

        var history = await service.GetOwnTransactionsAsync(player.SubjectId, null, null, default);

        Assert.True(history.IsSuccess);
        var historyEntries = history.Value!;
        Assert.Equal(wallet.Balance, openingBalance + historyEntries.Sum(entry => entry.Amount));
        Assert.Equal(new[] { -25m, -10m, 40m }, historyEntries.Select(entry => entry.Amount).Order().ToArray());
    }

    [SqlServerFact]
    public async Task EverySuccessfulOperation_HasExactlyOneSignedLedgerEntry()
    {
        await fixture.ResetAsync();
        const decimal openingBalance = 500m;
        var player = await SeedPlayerAsync(openingBalance);
        var clock = new MutableTimeProvider(Now);

        await using var db = fixture.CreateContext();
        var service = new WalletService(db, clock);

        foreach (var (amount, reference) in new[] { (10m, "b1"), (20m, "b2"), (30m, "b3") })
        {
            clock.UtcNow = clock.UtcNow.AddMinutes(1);
            var result = await service.PlaceBetAsync(player.SubjectId, Request("BET", amount, reference), default);
            Assert.True(result.IsSuccess);
        }

        foreach (var (amount, reference) in new[] { (15m, "b1"), (25m, "b2") })
        {
            clock.UtcNow = clock.UtcNow.AddMinutes(1);
            var result = await service.RecordWinAsync(player.PlayerId, Request("WIN", amount, reference), default);
            Assert.True(result.IsSuccess);
        }

        var wallet = await UsdWalletAsync(db, player.PlayerId);
        var ledger = await LedgerAsync(db, wallet.Id);

        Assert.Equal(5, ledger.Count);
        Assert.Equal(480m, wallet.Balance);
        Assert.Equal(openingBalance + ledger.Sum(entry => entry.Amount), wallet.Balance);
        Assert.All(ledger, entry => Assert.Equal(entry.BalanceBefore + entry.Amount, entry.BalanceAfter));
    }

    [SqlServerFact]
    public async Task FailedOperation_LeavesNoPartialLedgerOrBalanceChange()
    {
        await fixture.ResetAsync();
        const decimal openingBalance = 100m;
        var player = await SeedPlayerAsync(openingBalance);

        await using var failingDb = fixture.CreateContext();
        var failing = new WalletService(new FailingSaveWalletDbContext(failingDb), new MutableTimeProvider(Now));

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            failing.PlaceBetAsync(player.SubjectId, Request("BET", 25m, "bet-fail"), default));

        await using (var verify = fixture.CreateContext())
        {
            Assert.Equal(openingBalance, (await UsdWalletAsync(verify, player.PlayerId)).Balance);
            Assert.Empty(await verify.WalletTransactions.ToListAsync());
        }

        await using var db = fixture.CreateContext();
        var service = new WalletService(db, new MutableTimeProvider(Now));
        var result = await service.PlaceBetAsync(player.SubjectId, Request("BET", 10m, "bet-ok"), default);
        Assert.True(result.IsSuccess);

        var wallet = await UsdWalletAsync(db, player.PlayerId);
        var ledger = await LedgerAsync(db, wallet.Id);

        Assert.Equal(90m, wallet.Balance);
        Assert.Equal(openingBalance + ledger.Sum(entry => entry.Amount), wallet.Balance);
        Assert.Equal(-10m, Assert.Single(ledger).Amount);
    }

    [SqlServerFact]
    public async Task DuplicateReference_DoesNotChangeTheReconciledSum()
    {
        await fixture.ResetAsync();
        const decimal openingBalance = 100m;
        var player = await SeedPlayerAsync(openingBalance);

        var first = await PlaceBetAsync(player.SubjectId, 10m, "bet-dup");
        var second = await PlaceBetAsync(player.SubjectId, 10m, "bet-dup");

        Assert.True(first.IsSuccess);
        Assert.False(second.IsSuccess);
        Assert.Equal(WalletErrors.DuplicateBetReference.Code, second.Error!.Code);

        await using var db = fixture.CreateContext();
        var wallet = await UsdWalletAsync(db, player.PlayerId);
        var ledger = await LedgerAsync(db, wallet.Id);

        Assert.Equal(90m, wallet.Balance);
        Assert.Equal(openingBalance + ledger.Sum(entry => entry.Amount), wallet.Balance);
        Assert.Equal(-10m, Assert.Single(ledger).Amount);
    }

    private async Task<Wallet.Application.Common.Result<WalletTransactionResponse>> PlaceBetAsync(
        string subjectId,
        decimal amount,
        string referenceId)
    {
        await using var db = fixture.CreateContext();
        return await new WalletService(db, new MutableTimeProvider(Now))
            .PlaceBetAsync(subjectId, Request("BET", amount, referenceId), default);
    }

    private async Task<SeededPlayer> SeedPlayerAsync(decimal usdBalance)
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

            db.Wallets.Add(wallet);
        }

        await db.SaveChangesAsync();
        return new SeededPlayer(playerId, subjectId);
    }

    private static WalletTransactionRequest Request(string type, decimal amount, string referenceId) =>
        new(type, Currency.Usd.Code, amount, referenceId, null);

    private static async Task<WalletAggregate> UsdWalletAsync(WalletDbContext db, Guid playerId)
    {
        var wallets = await db.Wallets.Where(wallet => wallet.PlayerId == playerId).ToListAsync();
        return wallets.Single(wallet => wallet.Currency == Currency.Usd);
    }

    private static Task<List<WalletTransaction>> LedgerAsync(WalletDbContext db, Guid walletId) =>
        db.WalletTransactions
            .AsNoTracking()
            .Where(entry => entry.WalletId == walletId)
            .ToListAsync();

    private sealed record SeededPlayer(Guid PlayerId, string SubjectId);
}
