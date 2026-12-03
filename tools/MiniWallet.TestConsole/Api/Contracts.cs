using System.Text.Json.Serialization;

namespace MiniWallet.TestConsole.Api;

// These records mirror the response contracts of the running APIs
// (Users.Application.Players.PlayerContracts and Wallet.Application.Wallets.WalletContracts).

/// <summary><c>GET /api/v1/players/me</c> and <c>GET /api/v1/players/{playerId}</c>.</summary>
public sealed record PlayerProfileDto(
    Guid Id,
    string DisplayName,
    string Email,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary><c>GET /api/v1/wallets/me</c> and <c>GET /api/v1/wallets/{playerId}</c>.</summary>
public sealed record WalletDto(
    Guid Id,
    Guid PlayerId,
    string Currency,
    decimal Balance,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>An entry of the wallet ledger; <c>Amount</c> is signed (BET negative, WIN positive).</summary>
public sealed record WalletTransactionDto(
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

/// <summary>
/// Body of <c>POST /api/v1/wallets/transactions</c>. The amount is always a positive magnitude and the
/// type decides the direction. <c>playerId</c> is omitted for BET (the API resolves the wallet from the
/// token) and required for WIN.
/// </summary>
public sealed record TransactionRequest(
    string Type,
    string Currency,
    decimal Amount,
    string ReferenceId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? PlayerId = null);
