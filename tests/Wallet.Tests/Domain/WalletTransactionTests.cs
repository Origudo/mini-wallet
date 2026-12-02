using Wallet.Domain.Common;
using Wallet.Domain.Wallets;

namespace Wallet.Tests.Domain;

public sealed class WalletTransactionTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Record_StoresEntryWithBalancesAndReference()
    {
        var walletId = Guid.NewGuid();
        var playerId = Guid.NewGuid();

        var transaction = WalletTransaction.Record(walletId, playerId, WalletTransactionType.Bet, 25m, 100m, 75m, " bet-1 ", Now);

        Assert.NotEqual(Guid.Empty, transaction.Id);
        Assert.Equal(walletId, transaction.WalletId);
        Assert.Equal(playerId, transaction.PlayerId);
        Assert.Equal(WalletTransactionType.Bet, transaction.Type);
        Assert.Equal(25m, transaction.Amount);
        Assert.Equal(100m, transaction.BalanceBefore);
        Assert.Equal(75m, transaction.BalanceAfter);
        Assert.Equal("bet-1", transaction.ReferenceId);
        Assert.Equal(Now, transaction.CreatedAt);
    }

    [Fact]
    public void Record_AcceptsCreditDirection()
    {
        var transaction = WalletTransaction.Record(Guid.NewGuid(), Guid.NewGuid(), WalletTransactionType.Win, 10m, 5m, 15m, "win-1", Now);

        Assert.Equal(15m, transaction.BalanceAfter);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Record_WithNonPositiveAmount_Throws(int amount) =>
        Assert.Throws<DomainException>(() =>
            WalletTransaction.Record(Guid.NewGuid(), Guid.NewGuid(), WalletTransactionType.Bet, amount, 10m, 10m - amount, "ref-1", Now));

    [Fact]
    public void Record_WithAmountThatDoesNotMatchBalanceChange_Throws() =>
        Assert.Throws<DomainException>(() =>
            WalletTransaction.Record(Guid.NewGuid(), Guid.NewGuid(), WalletTransactionType.Bet, 10m, 100m, 95m, "ref-1", Now));

    [Fact]
    public void Record_WithNegativeResultingBalance_Throws() =>
        Assert.Throws<DomainException>(() =>
            WalletTransaction.Record(Guid.NewGuid(), Guid.NewGuid(), WalletTransactionType.Bet, 15m, 10m, -5m, "ref-1", Now));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Record_WithoutReference_Throws(string? referenceId) =>
        Assert.Throws<DomainException>(() =>
            WalletTransaction.Record(Guid.NewGuid(), Guid.NewGuid(), WalletTransactionType.Bet, 5m, 10m, 5m, referenceId, Now));

    [Fact]
    public void Record_WithTooLongReference_Throws() =>
        Assert.Throws<DomainException>(() =>
            WalletTransaction.Record(
                Guid.NewGuid(),
                Guid.NewGuid(),
                WalletTransactionType.Bet,
                5m,
                10m,
                5m,
                new string('r', WalletTransaction.ReferenceIdMaxLength + 1),
                Now));

    [Fact]
    public void Record_WithoutWalletOrPlayer_Throws()
    {
        Assert.Throws<DomainException>(() =>
            WalletTransaction.Record(Guid.Empty, Guid.NewGuid(), WalletTransactionType.Bet, 5m, 10m, 5m, "ref", Now));

        Assert.Throws<DomainException>(() =>
            WalletTransaction.Record(Guid.NewGuid(), Guid.Empty, WalletTransactionType.Bet, 5m, 10m, 5m, "ref", Now));
    }

    [Fact]
    public void Record_WithTooManyDecimals_Throws() =>
        Assert.Throws<DomainException>(() =>
            WalletTransaction.Record(Guid.NewGuid(), Guid.NewGuid(), WalletTransactionType.Bet, 0.000000001m, 1m, 0.999999999m, "ref", Now));
}
