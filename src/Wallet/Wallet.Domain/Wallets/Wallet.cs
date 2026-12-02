using Wallet.Domain.Common;

namespace Wallet.Domain.Wallets;

/// <summary>
/// A player's wallet for one currency. A player owns exactly one wallet per
/// supported currency, and the balance can never become negative.
/// </summary>
public sealed class Wallet
{
    private Wallet()
    {
    }

    private Wallet(Guid id, Guid playerId, Currency currency, DateTimeOffset createdAt)
    {
        Id = id;
        PlayerId = playerId;
        Currency = currency;
        Balance = 0m;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    /// <summary>Identifier owned by the Users service; no database foreign key crosses services.</summary>
    public Guid PlayerId { get; private set; }

    public Currency Currency { get; private set; } = null!;

    public decimal Balance { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Wallet Create(Guid playerId, Currency? currency, DateTimeOffset now)
    {
        if (playerId == Guid.Empty)
        {
            throw new DomainException("Player id is required.");
        }

        if (currency is null)
        {
            throw new DomainException("Currency is required.");
        }

        return new Wallet(Guid.NewGuid(), playerId, currency, now);
    }

    /// <summary>Adds funds. Direction and ledger recording are applied by the caller.</summary>
    public void Credit(decimal amount, DateTimeOffset now)
    {
        Money.EnsurePositive(amount);
        Balance += amount;
        UpdatedAt = now;
    }

    /// <summary>Removes funds, refusing to take the balance below zero.</summary>
    public void Debit(decimal amount, DateTimeOffset now)
    {
        Money.EnsurePositive(amount);

        if (amount > Balance)
        {
            throw new DomainException("Wallet balance cannot become negative.");
        }

        Balance -= amount;
        UpdatedAt = now;
    }
}
