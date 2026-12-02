using Wallet.Domain.Common;

namespace Wallet.Domain.Wallets;

/// <summary>The direction a transaction type moves money in.</summary>
public enum WalletTransactionDirection
{
    Debit,
    Credit
}

/// <summary>
/// Kind of ledger movement. New kinds (WITHDRAWAL, REFUND, BONUS, JACKPOT, ...) are added as
/// static instances with their direction and require no schema change because the code is
/// stored as text.
/// </summary>
public sealed record WalletTransactionType
{
    public const int CodeMaxLength = 16;

    public static WalletTransactionType Bet { get; } = new("BET", WalletTransactionDirection.Debit);

    public static WalletTransactionType Win { get; } = new("WIN", WalletTransactionDirection.Credit);

    public static IReadOnlyList<WalletTransactionType> Supported { get; } = [Bet, Win];

    private WalletTransactionType(string code, WalletTransactionDirection direction)
    {
        Code = code;
        Direction = direction;
    }

    public string Code { get; }

    /// <summary>Whether the type increases or decreases the wallet balance.</summary>
    public WalletTransactionDirection Direction { get; }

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
