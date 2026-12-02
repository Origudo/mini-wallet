using Wallet.Domain.Common;

namespace Wallet.Domain.Wallets;

/// <summary>
/// Currency a wallet is denominated in. Only the supported set can be constructed,
/// so an invalid currency can never reach the database.
/// </summary>
public sealed record Currency
{
    public const int CodeMaxLength = 3;

    private Currency(string code) => Code = code;

    public static Currency Usd { get; } = new("USD");

    public static Currency Eur { get; } = new("EUR");

    public static Currency Btc { get; } = new("BTC");

    public static IReadOnlyList<Currency> Supported { get; } = [Usd, Eur, Btc];

    public string Code { get; }

    public static Currency From(string? code)
    {
        var normalized = code?.Trim().ToUpperInvariant();
        var currency = Supported.FirstOrDefault(candidate => candidate.Code == normalized);

        return currency
            ?? throw new DomainException(
                $"Currency '{code}' is not supported. Supported currencies: {string.Join(", ", Supported.Select(currency => currency.Code))}.");
    }

    public override string ToString() => Code;
}
