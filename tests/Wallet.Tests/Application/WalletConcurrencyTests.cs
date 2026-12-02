using Microsoft.EntityFrameworkCore;
using Wallet.Application.Wallets;
using Wallet.Domain.Common;
using Wallet.Domain.Wallets;
using Wallet.Infrastructure.Persistence;
using Wallet.Tests.TestSupport;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Tests.Application;

/// <summary>
/// Exercises concurrent bets and payouts against a real SQL Server. Each read-modify-write
/// holds an update lock on the wallet row, so concurrent requests must serialise: every
/// committed ledger entry chains exactly onto the previous balance, the balance can never go
/// negative and a bet can only be settled once.
/// </summary>
[Collection(WalletDatabaseCollection.Name)]
public sealed class WalletConcurrencyTests(WalletDatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    [SqlServerFact]
    public async Task ConcurrentBets_ApplyEveryAmountExactlyOnce()
    {
        await fixture.ResetAsync();
        const decimal openingBalance = 1000m;
        var player = await SeedPlayerAsync(openingBalance);
        var amounts = new[] { 10m, 20m, 30m, 40m, 50m, 60m, 70m, 80m };

        using var timeout = new CancellationTokenSource(Timeout);
        var outcomes = await Task.WhenAll(amounts.Select((amount, index) =>
            BetAsync(player.SubjectId, amount, $"bet-{index}", timeout.Token)));

        Assert.All(outcomes, outcome => Assert.True(outcome.Succeeded, outcome.Reason));

        await using var db = fixture.CreateContext();
        var wallet = await UsdWalletAsync(db, player.PlayerId);
        var ledger = await LedgerAsync(db, wallet.Id);

        Assert.Equal(openingBalance - amounts.Sum(), wallet.Balance);
        Assert.Equal(amounts.Order(), ledger.Select(entry => Math.Abs(entry.Amount)).Order());
        AssertLedgerChain(ledger, openingBalance, openingBalance - amounts.Sum());
        Assert.All(ledger, entry => Assert.Equal(WalletTransactionType.Bet, entry.Type));
        Assert.All(ledger, entry => Assert.True(entry.Amount < 0m));
        Assert.Equal(openingBalance + ledger.Sum(entry => entry.Amount), wallet.Balance);
        Assert.All(ledger, entry => Assert.Equal(entry.BalanceBefore + entry.Amount, entry.BalanceAfter));

        var history = await new WalletService(db, new MutableTimeProvider(Now))
            .GetOwnTransactionsAsync(player.SubjectId, null, null, default);
        Assert.Equal(amounts.Length, history.Value!.Count);
    }

    [SqlServerFact]
    public async Task ConcurrentBets_BeyondAvailableBalance_KeepBalanceNonNegative()
    {
        await fixture.ResetAsync();
        const decimal openingBalance = 100m;
        const decimal amount = 30m;
        var player = await SeedPlayerAsync(openingBalance);

        using var timeout = new CancellationTokenSource(Timeout);
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(index =>
            BetAsync(player.SubjectId, amount, $"bet-over-{index}", timeout.Token)));

        var succeeded = outcomes.Count(outcome => outcome.Succeeded);
        Assert.Equal(3, succeeded);

        await using var db = fixture.CreateContext();
        var wallet = await UsdWalletAsync(db, player.PlayerId);
        var ledger = await LedgerAsync(db, wallet.Id);

        Assert.Equal(openingBalance - succeeded * amount, wallet.Balance);
        Assert.True(wallet.Balance >= 0m);
        Assert.Equal(succeeded, ledger.Count);
        AssertLedgerChain(ledger, openingBalance, wallet.Balance);
        Assert.Equal(openingBalance + ledger.Sum(entry => entry.Amount), wallet.Balance);
        Assert.All(ledger, entry => Assert.Equal(entry.BalanceBefore + entry.Amount, entry.BalanceAfter));
    }

    [SqlServerFact]
    public async Task ConcurrentDuplicateBetReferences_ApplyExactlyOnce()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(100m);

        using var timeout = new CancellationTokenSource(Timeout);
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            BetAsync(player.SubjectId, 10m, "shared-reference", timeout.Token)));

        Assert.Equal(1, outcomes.Count(outcome => outcome.Succeeded));
        Assert.All(
            outcomes.Where(outcome => !outcome.Succeeded),
            outcome => Assert.Equal(WalletErrors.DuplicateBetReference.Code, outcome.Reason));

        await using var db = fixture.CreateContext();
        var wallet = await UsdWalletAsync(db, player.PlayerId);
        var ledger = await LedgerAsync(db, wallet.Id);

        Assert.Equal(90m, wallet.Balance);
        var entry = Assert.Single(ledger);
        Assert.Equal(-10m, entry.Amount);
        Assert.Equal(100m + ledger.Sum(item => item.Amount), wallet.Balance);
    }

    [SqlServerFact]
    public async Task ConcurrentWins_SettleTheReferencedBetOnce()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(100m);
        var bet = await BetAsync(player.SubjectId, 20m, "bet-settle-once", CancellationToken.None);
        Assert.True(bet.Succeeded, bet.Reason);

        using var timeout = new CancellationTokenSource(Timeout);
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            WinAsync(player.PlayerId, 50m, "bet-settle-once", timeout.Token)));

        Assert.Equal(1, outcomes.Count(outcome => outcome.Succeeded));
        Assert.All(
            outcomes.Where(outcome => !outcome.Succeeded),
            outcome => Assert.Equal(WalletErrors.BetAlreadySettled.Code, outcome.Reason));

        await using var db = fixture.CreateContext();
        var wallet = await UsdWalletAsync(db, player.PlayerId);
        var ledger = await LedgerAsync(db, wallet.Id);

        Assert.Equal(130m, wallet.Balance);
        Assert.Equal(2, ledger.Count);
        Assert.Single(ledger, entry => entry.Type == WalletTransactionType.Win);
        AssertLedgerChain(ledger, 100m, 130m);
        Assert.Equal(100m + ledger.Sum(entry => entry.Amount), wallet.Balance);
        Assert.All(ledger, entry => Assert.Equal(entry.BalanceBefore + entry.Amount, entry.BalanceAfter));
        Assert.Equal(-20m, ledger.Single(entry => entry.Type == WalletTransactionType.Bet).Amount);
        Assert.Equal(50m, ledger.Single(entry => entry.Type == WalletTransactionType.Win).Amount);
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

    private async Task<Outcome> BetAsync(string subjectId, decimal amount, string referenceId, CancellationToken cancellationToken)
    {
        await using var db = fixture.CreateContext();

        try
        {
            var result = await new WalletService(db, new MutableTimeProvider(Now))
                .PlaceBetAsync(subjectId, new WalletTransactionRequest("BET", Currency.Usd.Code, amount, referenceId, null), cancellationToken);

            return new Outcome(result.IsSuccess, result.Error?.Code);
        }
        catch (DomainException exception)
        {
            return new Outcome(false, exception.Message);
        }
    }

    private async Task<Outcome> WinAsync(Guid playerId, decimal amount, string referenceId, CancellationToken cancellationToken)
    {
        await using var db = fixture.CreateContext();

        try
        {
            var result = await new WalletService(db, new MutableTimeProvider(Now))
                .RecordWinAsync(playerId, new WalletTransactionRequest("WIN", Currency.Usd.Code, amount, referenceId, playerId), cancellationToken);

            return new Outcome(result.IsSuccess, result.Error?.Code);
        }
        catch (DomainException exception)
        {
            return new Outcome(false, exception.Message);
        }
    }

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

    /// <summary>
    /// Rebuilds the ledger chain from the opening balance: every entry must be reachable from
    /// the previous balance, each balance point may be used once (a repeat means a lost update)
    /// and the chain must end at the balance stored on the wallet.
    /// </summary>
    private static void AssertLedgerChain(IReadOnlyList<WalletTransaction> ledger, decimal openingBalance, decimal closingBalance)
    {
        Assert.NotEmpty(ledger);

        var byBalanceBefore = new Dictionary<decimal, WalletTransaction>();
        foreach (var entry in ledger)
        {
            Assert.True(
                byBalanceBefore.TryAdd(entry.BalanceBefore, entry),
                $"More than one ledger entry starts at balance {entry.BalanceBefore}, which indicates a lost update.");
        }

        var current = openingBalance;
        var visited = 0;

        while (byBalanceBefore.TryGetValue(current, out var entry))
        {
            current = entry.BalanceAfter;
            visited++;
        }

        Assert.Equal(ledger.Count, visited);
        Assert.Equal(closingBalance, current);
    }

    private sealed record SeededPlayer(Guid PlayerId, string SubjectId);

    private sealed record Outcome(bool Succeeded, string? Reason);
}
