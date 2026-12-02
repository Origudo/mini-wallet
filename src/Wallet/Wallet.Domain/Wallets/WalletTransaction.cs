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

    /// <summary>Signed ledger amount: negative for debits, positive for credits.</summary>
    public decimal Amount { get; private set; }

    public decimal BalanceBefore { get; private set; }

    public decimal BalanceAfter { get; private set; }

    /// <summary>External reference this entry settles (for example a bet or payout id).</summary>
    public string ReferenceId { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// Records an entry for an already-applied balance change. <paramref name="amount"/> is signed:
    /// negative for a debit (BET) and positive for a credit (WIN); the sign must match the type's
    /// direction. The entry must move the balance by exactly that amount and never produce a
    /// negative balance.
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

        Money.EnsureScale(amount, "Transaction amount");

        var expectedSign = type.Direction == WalletTransactionDirection.Debit ? -1 : 1;
        if (Math.Sign(amount) != expectedSign)
        {
            throw new DomainException(
                $"A {type.Code} transaction amount must be {(expectedSign < 0 ? "negative" : "positive")}.");
        }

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

        if (balanceAfter != balanceBefore + amount)
        {
            throw new DomainException("Transaction amount must equal the change between the before and after balances.");
        }

        return new WalletTransaction(Guid.NewGuid(), walletId, playerId, type, amount, balanceBefore, balanceAfter, reference, createdAt);
    }
}
