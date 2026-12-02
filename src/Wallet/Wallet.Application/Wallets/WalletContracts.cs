namespace Wallet.Application.Wallets;

public sealed record WalletResponse(
    Guid Id,
    Guid PlayerId,
    string Currency,
    decimal Balance,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// A wallet transaction. <see cref="PlayerId"/> is only read for WIN, where the administrator
/// names the player being paid out; BET always uses the identity from the access token.
/// </summary>
public sealed record WalletTransactionRequest(
    string Type,
    string Currency,
    decimal Amount,
    string ReferenceId,
    Guid? PlayerId);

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
