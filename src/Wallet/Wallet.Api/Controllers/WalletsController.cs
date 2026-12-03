using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wallet.Api.Extensions;
using Wallet.Application.Common;
using Wallet.Application.Wallets;
using Wallet.Domain.Wallets;

namespace Wallet.Api.Controllers;

/// <summary>
/// Wallet balances, transaction history and game transactions.
/// </summary>
/// <remarks>
/// A single endpoint records every supported transaction type: players place a BET on their own wallet
/// (the wallet is resolved from the access token and a supplied player id must match it) and administrators
/// record a WIN for any player. Player routes use the token's subject; admin routes address a player by id.
/// </remarks>
[ApiController]
[Route("api/v1/wallets")]
public sealed class WalletsController(
    WalletService wallets,
    IAuthorizationService authorization,
    ILogger<WalletsController> logger) : ControllerBase
{
    /// <summary>Records a BET or a WIN transaction.</summary>
    /// <remarks>
    /// The required role depends on the transaction type:
    ///
    /// - `BET` requires the `player` role and debits the caller's own wallet.
    /// - `WIN` requires the `admin` role and credits the wallet of the player named in the body.
    ///
    /// Amounts are always supplied as a positive magnitude. The application derives the sign, so the stored
    /// ledger amount is negative for `BET` and positive for `WIN`; the caller cannot override the direction.
    /// Zero, negative and over-precise amounts (more than 8 decimal places) are rejected.
    ///
    /// Ownership: a `BET` never targets another player because the wallet is resolved from the token. If the
    /// body contains a `playerId` that differs from the authenticated player the request is rejected with
    /// `player_id_mismatch`. A `WIN` requires `playerId` and settles an existing `BET` with the same
    /// `referenceId` on the same wallet and currency; a bet can be settled only once.
    ///
    /// Idempotency: `referenceId` is the caller's transaction reference (for example a bet id). The combination
    /// of wallet, type and reference is unique, so replaying a bet returns `bet_reference_exists` instead of
    /// creating a second entry.
    ///
    /// Consistency: the wallet row is locked for the duration of the transaction, so concurrent requests cannot
    /// lose an update or overdraw the wallet, and a balance can never become negative. The ledger entry and the
    /// balance change are committed together, and every entry satisfies `BalanceAfter = BalanceBefore + Amount`.
    /// </remarks>
    /// <response code="201">Transaction recorded. The response carries the signed ledger amount.</response>
    /// <response code="400">
    /// Invalid request: a missing `referenceId`, an unsupported currency or type, a non-positive amount,
    /// more than 8 decimal places, or insufficient funds for a BET. Details are in the `code` extension
    /// (`reference_id_required`, `domain_rule_violation`, ...).
    /// </response>
    /// <response code="401">Missing, expired or invalid bearer token.</response>
    /// <response code="403">
    /// The token lacks the role required by the transaction type, or a BET supplied a `playerId` that does not
    /// belong to the authenticated player (`player_id_mismatch`).
    /// </response>
    /// <response code="404">The wallet was not found, or a WIN references an unknown bet.</response>
    /// <response code="409">
    /// A BET with this reference already exists (`bet_reference_exists`), or the referenced bet was already
    /// settled (`bet_already_settled`).
    /// </response>
    [HttpPost("transactions")]
    [Authorize]
    [ProducesResponseType<WalletTransactionResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RecordTransaction(
        WalletTransactionRequest request,
        CancellationToken cancellationToken)
    {
        var type = WalletTransactionType.From(request.Type);

        if (type == WalletTransactionType.Bet)
        {
            if (!await IsAllowedAsync(AuthorizationPolicies.PlayerOnly))
            {
                return Forbid();
            }

            return Transaction(await wallets.PlaceBetAsync(User.GetSubjectId(), request, cancellationToken));
        }

        if (type == WalletTransactionType.Win)
        {
            if (!await IsAllowedAsync(AuthorizationPolicies.AdminOnly))
            {
                return Forbid();
            }

            return Transaction(await wallets.RecordWinAsync(request.PlayerId ?? Guid.Empty, request, cancellationToken));
        }

        // Defensive: a newly supported transaction type must be wired to a handler here.
        return Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Invalid request",
            detail: $"Transaction type '{type.Code}' is not accepted by this endpoint.");
    }

    /// <summary>Returns the authenticated player's wallets.</summary>
    /// <remarks>
    /// Wallets are provisioned automatically by the Wallet worker after the player profile is created and the
    /// `PlayerRegistered` event is consumed, so a newly registered player may have no wallets for a few seconds
    /// (`wallets_not_found`). One wallet exists per supported currency: USD, EUR and BTC.
    ///
    /// Requires the `player` role.
    /// </remarks>
    /// <response code="200">All wallets owned by the authenticated player.</response>
    /// <response code="401">Missing, expired or invalid bearer token.</response>
    /// <response code="403">The token does not carry the `player` role.</response>
    /// <response code="404">The player has no wallets yet (`wallets_not_found`).</response>
    [HttpGet("me")]
    [Authorize(Policy = AuthorizationPolicies.PlayerOnly)]
    [ProducesResponseType<IReadOnlyList<WalletResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMine(CancellationToken cancellationToken)
    {
        var result = await wallets.GetOwnWalletsAsync(User.GetSubjectId(), cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    /// <summary>Returns the authenticated player's transaction history, newest first.</summary>
    /// <remarks>
    /// Amounts in the response are signed ledger values: negative for `BET` (debit) and positive for `WIN`
    /// (credit). Each entry includes the balance before and after it was applied, so history can be audited and
    /// reconciled against the current balance.
    ///
    /// Requires the `player` role.
    /// </remarks>
    /// <param name="currency">Optional currency filter: `USD`, `EUR` or `BTC`. Omit to return all currencies.</param>
    /// <param name="take">
    /// Maximum number of entries to return, newest first. Defaults to 50; values above 200 are capped at 200.
    /// </param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <response code="200">Ledger entries for the authenticated player, newest first.</response>
    /// <response code="400">The currency filter is not supported (`domain_rule_violation`).</response>
    /// <response code="401">Missing, expired or invalid bearer token.</response>
    /// <response code="403">The token does not carry the `player` role.</response>
    /// <response code="404">The player has no wallets yet (`wallets_not_found`).</response>
    [HttpGet("me/transactions")]
    [Authorize(Policy = AuthorizationPolicies.PlayerOnly)]
    [ProducesResponseType<IReadOnlyList<WalletTransactionResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMyTransactions(
        [FromQuery] string? currency,
        [FromQuery] int? take,
        CancellationToken cancellationToken)
    {
        var result = await wallets.GetOwnTransactionsAsync(User.GetSubjectId(), currency, take, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    /// <summary>Returns any player's wallets. Admin only.</summary>
    /// <remarks>
    /// Used by back-office tooling to inspect balances. Requires the `admin` role; the player id is addressed
    /// directly, so a player token is rejected with 403.
    /// </remarks>
    /// <param name="playerId">Identifier of the player whose wallets are returned.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <response code="200">All wallets owned by the requested player.</response>
    /// <response code="401">Missing, expired or invalid bearer token.</response>
    /// <response code="403">The token does not carry the `admin` role.</response>
    /// <response code="404">The player has no wallets (`wallets_not_found`).</response>
    [HttpGet("{playerId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType<IReadOnlyList<WalletResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetByPlayer(Guid playerId, CancellationToken cancellationToken)
    {
        var result = await wallets.GetWalletsAsync(playerId, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    /// <summary>Returns any player's transaction history, newest first. Admin only.</summary>
    /// <remarks>
    /// Returns signed ledger amounts (negative for `BET`, positive for `WIN`) with the balance before and after
    /// each entry. Requires the `admin` role.
    /// </remarks>
    /// <param name="playerId">Identifier of the player whose transactions are returned.</param>
    /// <param name="currency">Optional currency filter: `USD`, `EUR` or `BTC`. Omit to return all currencies.</param>
    /// <param name="take">
    /// Maximum number of entries to return, newest first. Defaults to 50; values above 200 are capped at 200.
    /// </param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <response code="200">Ledger entries for the requested player, newest first.</response>
    /// <response code="400">The currency filter is not supported (`domain_rule_violation`).</response>
    /// <response code="401">Missing, expired or invalid bearer token.</response>
    /// <response code="403">The token does not carry the `admin` role.</response>
    /// <response code="404">The player has no wallets (`wallets_not_found`).</response>
    [HttpGet("{playerId:guid}/transactions")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType<IReadOnlyList<WalletTransactionResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTransactions(
        Guid playerId,
        [FromQuery] string? currency,
        [FromQuery] int? take,
        CancellationToken cancellationToken)
    {
        var result = await wallets.GetTransactionsAsync(playerId, currency, take, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    /// <summary>
    /// The created resource is a ledger entry exposed through the transaction history, so
    /// there is no GET-by-id route to point a Location header at.
    /// </summary>
    private IActionResult Transaction(Result<WalletTransactionResponse> result)
    {
        if (!result.IsSuccess)
        {
            // Rejections are logged with their business keys by WalletService.
            return result.ToProblemResult(this);
        }

        var transaction = result.Value!;

        logger.LogInformation(
            "{TransactionType} processed for player {PlayerId}: {Amount} {Currency} on reference {ReferenceId} (transaction {TransactionId}, wallet {WalletId}, balance {BalanceBefore} -> {BalanceAfter})",
            transaction.Type,
            transaction.PlayerId,
            transaction.Amount,
            transaction.Currency,
            transaction.ReferenceId,
            transaction.Id,
            transaction.WalletId,
            transaction.BalanceBefore,
            transaction.BalanceAfter);

        return StatusCode(StatusCodes.Status201Created, transaction);
    }

    private async Task<bool> IsAllowedAsync(string policy) =>
        (await authorization.AuthorizeAsync(User, policy)).Succeeded;
}
