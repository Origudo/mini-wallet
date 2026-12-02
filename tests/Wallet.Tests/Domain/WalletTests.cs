using Wallet.Domain.Common;
using Wallet.Domain.Wallets;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Tests.Domain;

public sealed class WalletTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_StartsWithZeroBalance()
    {
        var wallet = WalletAggregate.Create(Guid.NewGuid(), "subject-1", Currency.Usd, Now);

        Assert.Equal(0m, wallet.Balance);
        Assert.NotEqual(Guid.Empty, wallet.Id);
        Assert.Equal(Now, wallet.CreatedAt);
        Assert.Equal(Now, wallet.UpdatedAt);
    }

    [Fact]
    public void Create_KeepsPlayerSubjectAndCurrency()
    {
        var playerId = Guid.NewGuid();

        var wallet = WalletAggregate.Create(playerId, "  subject-1  ", Currency.Btc, Now);

        Assert.Equal(playerId, wallet.PlayerId);
        Assert.Equal("subject-1", wallet.SubjectId);
        Assert.Equal(Currency.Btc, wallet.Currency);
    }

    [Fact]
    public void Create_WithoutPlayer_Throws() =>
        Assert.Throws<DomainException>(() => WalletAggregate.Create(Guid.Empty, "subject-1", Currency.Usd, Now));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Create_WithoutSubject_Throws(string? subjectId) =>
        Assert.Throws<DomainException>(() => WalletAggregate.Create(Guid.NewGuid(), subjectId, Currency.Usd, Now));

    [Fact]
    public void Create_WithTooLongSubject_Throws() =>
        Assert.Throws<DomainException>(() =>
            WalletAggregate.Create(Guid.NewGuid(), new string('s', WalletAggregate.SubjectIdMaxLength + 1), Currency.Usd, Now));

    [Fact]
    public void Create_WithoutCurrency_Throws() =>
        Assert.Throws<DomainException>(() => WalletAggregate.Create(Guid.NewGuid(), "subject-1", null, Now));

    [Fact]
    public void Credit_IncreasesBalanceAndUpdatesTimestamp()
    {
        var wallet = WalletAggregate.Create(Guid.NewGuid(), "subject-1", Currency.Usd, Now);
        var later = Now.AddMinutes(5);

        wallet.Credit(150.25m, later);

        Assert.Equal(150.25m, wallet.Balance);
        Assert.Equal(later, wallet.UpdatedAt);
        Assert.Equal(Now, wallet.CreatedAt);
    }

    [Fact]
    public void Debit_DecreasesBalance()
    {
        var wallet = WalletAggregate.Create(Guid.NewGuid(), "subject-1", Currency.Usd, Now);
        wallet.Credit(100m, Now);

        wallet.Debit(40.50m, Now);

        Assert.Equal(59.50m, wallet.Balance);
    }

    [Fact]
    public void Debit_BeyondBalance_ThrowsAndKeepsBalance()
    {
        var wallet = WalletAggregate.Create(Guid.NewGuid(), "subject-1", Currency.Usd, Now);
        wallet.Credit(10m, Now);

        Assert.Throws<DomainException>(() => wallet.Debit(10.00000001m, Now));
        Assert.Equal(10m, wallet.Balance);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Credit_WithNonPositiveAmount_Throws(int amount)
    {
        var wallet = WalletAggregate.Create(Guid.NewGuid(), "subject-1", Currency.Usd, Now);

        Assert.Throws<DomainException>(() => wallet.Credit(amount, Now));
        Assert.Equal(0m, wallet.Balance);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Debit_WithNonPositiveAmount_Throws(int amount)
    {
        var wallet = WalletAggregate.Create(Guid.NewGuid(), "subject-1", Currency.Usd, Now);

        Assert.Throws<DomainException>(() => wallet.Debit(amount, Now));
    }

    [Fact]
    public void Credit_WithMoreThanEightDecimals_Throws()
    {
        var wallet = WalletAggregate.Create(Guid.NewGuid(), "subject-1", Currency.Btc, Now);

        Assert.Throws<DomainException>(() => wallet.Credit(0.000000001m, Now));
        Assert.Equal(0m, wallet.Balance);
    }

    [Fact]
    public void Credit_WithExactlyOneSatoshi_IsAllowed()
    {
        var wallet = WalletAggregate.Create(Guid.NewGuid(), "subject-1", Currency.Btc, Now);

        wallet.Credit(0.00000001m, Now);

        Assert.Equal(0.00000001m, wallet.Balance);
    }
}
