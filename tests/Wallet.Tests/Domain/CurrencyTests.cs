using Wallet.Domain.Common;
using Wallet.Domain.Wallets;

namespace Wallet.Tests.Domain;

public sealed class CurrencyTests
{
    [Theory]
    [InlineData("USD", "USD")]
    [InlineData("usd", "USD")]
    [InlineData(" eur ", "EUR")]
    [InlineData("Btc", "BTC")]
    public void From_SupportedCurrency_IsAccepted(string input, string expected)
    {
        Assert.Equal(expected, Currency.From(input).Code);
    }

    [Theory]
    [InlineData("JPY")]
    [InlineData("")]
    [InlineData("USDT")]
    public void From_UnsupportedCurrency_IsRejected(string input) =>
        Assert.Throws<DomainException>(() => Currency.From(input));

    [Fact]
    public void Supported_ContainsExactlyUsdEurAndBtc()
    {
        Assert.Equal(["BTC", "EUR", "USD"], Currency.Supported.Select(currency => currency.Code).Order());
    }

    [Fact]
    public void Equality_IsByCode()
    {
        Assert.Equal(Currency.Usd, Currency.From("usd"));
        Assert.NotEqual(Currency.Usd, Currency.Eur);
    }
}
