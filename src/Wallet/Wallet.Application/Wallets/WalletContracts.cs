namespace Wallet.Application.Wallets;

/// <summary>A single wallet balance for one currency.</summary>
/// <param name="Id">Unique identifier of the wallet.</param>
/// <param name="PlayerId">Identifier of the player who owns the wallet (owned by the Users service).</param>
/// <param name="Currency">Wallet currency: <c>USD</c>, <c>EUR</c> or <c>BTC</c>.</param>
/// <param name="Balance">Current balance. Always non-negative, stored with 8 decimal places.</param>
/// <param name="CreatedAt">When the wallet was provisioned (UTC).</param>
/// <param name="UpdatedAt">When the balance last changed (UTC).</param>
public sealed record WalletResponse(
    Guid Id,
    Guid PlayerId,
    string Currency,
    decimal Balance,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// A request to record a BET or WIN against a wallet. Amounts are always supplied as a positive
/// magnitude; the transaction type determines the direction of the money movement.
/// </summary>
/// <param name="Type">
/// Transaction type. Supported values: <c>BET</c> (debit, requires the <c>player</c> role) and
/// <c>WIN</c> (credit, requires the <c>admin</c> role). Case-insensitive.
/// </param>
/// <param name="Currency">Wallet currency: <c>USD</c>, <c>EUR</c> or <c>BTC</c>. Case-insensitive.</param>
/// <param name="Amount">
/// Positive amount to move. Zero and negative values are rejected, as are values with more than
/// 8 decimal places. For BET this is the stake; for WIN this is the payout.
/// </param>
/// <param name="ReferenceId">
/// Caller-supplied transaction reference and idempotency key (for example a bet id). Required,
/// trimmed, maximum 128 characters. It is unique per wallet and type, so replaying a BET with the
/// same reference returns 409 instead of creating a second ledger entry. A WIN must reference the
/// bet it settles.
/// </param>
/// <param name="PlayerId">
/// The player the transaction applies to. <c>BET</c> ignores this for ownership (the wallet is always
/// resolved from the access token) but rejects a value that does not match the caller (403). <c>WIN</c>
/// requires it, because an administrator records the payout on the owning player's wallet.
/// </param>
public sealed record WalletTransactionRequest(
    string Type,
    string Currency,
    decimal Amount,
    string ReferenceId,
    Guid? PlayerId);

/// <summary>A recorded ledger entry. <see cref="Amount"/> is the signed value persisted in the ledger.</summary>
/// <param name="Id">Unique identifier of the ledger entry.</param>
/// <param name="WalletId">Wallet the entry belongs to.</param>
/// <param name="PlayerId">Player who owns the wallet.</param>
/// <param name="Currency">Wallet currency: <c>USD</c>, <c>EUR</c> or <c>BTC</c>.</param>
/// <param name="Type"><c>BET</c> or <c>WIN</c>.</param>
/// <param name="Amount">
/// Signed amount: negative for <c>BET</c> (debit) and positive for <c>WIN</c> (credit).
/// Always satisfies <c>BalanceAfter = BalanceBefore + Amount</c>.
/// </param>
/// <param name="BalanceBefore">Wallet balance before this entry was applied.</param>
/// <param name="BalanceAfter">Wallet balance after this entry was applied.</param>
/// <param name="ReferenceId">Reference supplied when the transaction was recorded.</param>
/// <param name="CreatedAt">When the entry was recorded (UTC).</param>
public sealed record WalletTransactionResponse(
    Guid Id,
    Guid WalletId,
    Guid PlayerId,
    string Currency,
    string Type,
    decimal Amount,
    decimal BalanceBefore,
    decimal BalanceAfter,
    string ReferenceId,
    DateTimeOffset CreatedAt);
