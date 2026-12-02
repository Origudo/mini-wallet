using Wallet.Domain.Common;

namespace Wallet.Domain.Wallets;

/// <summary>
/// Kind of ledger movement. New kinds (REFUND, BONUS, JACKPOT, ...) are added as
/// static instances and require no schema change because the code is stored as text.
/// </summary>
public sealed record WalletTransactionType
{
    public const int CodeMaxLength = 16;

    public static WalletTransactionType Bet { get; } = new("BET");

    public static WalletTransactionType Win { get; } = new("WIN");

    public static IReadOnlyList<WalletTransactionType> Supported { get; } = [Bet, Win];

    private WalletTransactionType(string code) => Code = code;

    public string Code { get; }

    public static WalletTransactionType From(string? code)
    {
        var normalized = code?.Trim().ToUpperInvariant();
        var type = Supported.FirstOrDefault(candidate => candidate.Code == normalized);

        return type
            ?? throw new DomainException(
                $"Transaction type '{code}' is not supported. Supported types: {string.Join(", ", Supported.Select(type => type.Code))}.");
    }

    public override string ToString() => Code;
}
