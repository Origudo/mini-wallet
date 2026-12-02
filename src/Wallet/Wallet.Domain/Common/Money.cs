namespace Wallet.Domain.Common;

/// <summary>
/// Financial amount rules shared by the wallet aggregate and its ledger entries.
/// Amounts are decimal only (never floating point). Eight decimal places are the
/// smallest unit of BTC (1 satoshi) and comfortably represent USD/EUR cents.
/// </summary>
public static class Money
{
    /// <summary>Total digits; leaves 10 integer digits (max 9,999,999,999.99999999).</summary>
    public const int Precision = 18;

    /// <summary>Fractional digits; covers BTC satoshis.</summary>
    public const int Scale = 8;

    public static decimal EnsurePositive(decimal amount, string name = "Amount")
    {
        if (amount <= 0m)
        {
            throw new DomainException($"{name} must be greater than zero.");
        }

        return EnsureScale(amount, name);
    }

    /// <summary>Rejects amounts with more fractional digits than the ledger scale.</summary>
    public static decimal EnsureScale(decimal amount, string name)
    {
        if (decimal.Round(amount, Scale) != amount)
        {
            throw new DomainException($"{name} cannot have more than {Scale} decimal places.");
        }

        return amount;
    }

    public static decimal EnsureNonNegative(decimal amount, string name)
    {
        if (amount < 0m)
        {
            throw new DomainException($"{name} cannot be negative.");
        }

        return amount;
    }
}
