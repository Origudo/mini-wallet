using Wallet.Domain.Common;
using Wallet.Domain.Wallets;

namespace Wallet.Tests.Domain;

public sealed class WalletTransactionTypeTests
{
    [Theory]
    [InlineData("BET", "BET")]
    [InlineData("bet", "BET")]
    [InlineData(" win ", "WIN")]
    public void From_SupportedType_IsAccepted(string input, string expected)
    {
        Assert.Equal(expected, WalletTransactionType.From(input).Code);
    }

    [Theory]
    [InlineData("REFUND")]
    [InlineData("DEPOSIT")]
    [InlineData("WITHDRAWAL")]
    [InlineData("")]
    [InlineData(null)]
    public void From_UnsupportedType_IsRejected(string? input) =>
        Assert.Throws<DomainException>(() => WalletTransactionType.From(input));

    [Fact]
    public void Supported_ContainsBetAndWin()
    {
        Assert.Equal(["BET", "WIN"], WalletTransactionType.Supported.Select(type => type.Code).Order());
    }
}
