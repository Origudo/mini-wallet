using Wallet.Domain.Common;

namespace Wallet.Domain.Wallets;

/// <summary>
/// Immutable ledger entry. Instances are only created through <see cref="Record"/>,
/// expose no mutators, and the database blocks deletes, so transaction history is
/// preserved for the lifetime of the wallet.
/// </summary>
public sealed class WalletTransaction
{
    public const int ReferenceIdMaxLength = 128;

    private WalletTransaction()
    {
    }

    private WalletTransaction(
        Guid id,
        Guid walletId,
        Guid playerId,
        WalletTransactionType type,
        decimal amount,
        decimal balanceBefore,
        decimal balanceAfter,
        string referenceId,
        DateTimeOffset createdAt)
    {
        Id = id;
        WalletId = walletId;
        PlayerId = playerId;
        Type = type;
        Amount = amount;
        BalanceBefore = balanceBefore;
        BalanceAfter = balanceAfter;
        ReferenceId = referenceId;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public Guid WalletId { get; private set; }

    public Guid PlayerId { get; private set; }

    public WalletTransactionType Type { get; private set; } = null!;

    public decimal Amount { get; private set; }

    public decimal BalanceBefore { get; private set; }

    public decimal BalanceAfter { get; private set; }

    /// <summary>External reference this entry settles (for example a bet or payout id).</summary>
    public string ReferenceId { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// Records an entry for an already-applied balance change. The entry must move the
    /// balance by exactly <paramref name="amount"/> and never produce a negative balance.
    /// </summary>
    public static WalletTransaction Record(
        Guid walletId,
        Guid playerId,
        WalletTransactionType? type,
        decimal amount,
        decimal balanceBefore,
        decimal balanceAfter,
        string? referenceId,
        DateTimeOffset createdAt)
    {
        if (walletId == Guid.Empty)
        {
            throw new DomainException("Wallet id is required.");
        }

        if (playerId == Guid.Empty)
        {
            throw new DomainException("Player id is required.");
        }

        if (type is null)
        {
            throw new DomainException("Transaction type is required.");
        }

        Money.EnsurePositive(amount, "Transaction amount");
        Money.EnsureNonNegative(balanceBefore, "Balance before");
        Money.EnsureNonNegative(balanceAfter, "Balance after");

        var reference = referenceId?.Trim();
        if (string.IsNullOrEmpty(reference))
        {
            throw new DomainException("Reference id is required.");
        }

        if (reference.Length > ReferenceIdMaxLength)
        {
            throw new DomainException($"Reference id cannot exceed {ReferenceIdMaxLength} characters.");
        }

        if (Math.Abs(balanceAfter - balanceBefore) != amount)
        {
            throw new DomainException("Transaction amount must match the change between the before and after balances.");
        }

        return new WalletTransaction(Guid.NewGuid(), walletId, playerId, type, amount, balanceBefore, balanceAfter, reference, createdAt);
    }
}
