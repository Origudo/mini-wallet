using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wallet.Api.Extensions;
using Wallet.Application.Common;
using Wallet.Application.Wallets;
using Wallet.Domain.Wallets;

namespace Wallet.Api.Controllers;

/// <summary>
/// Wallet balances, transaction history and game transactions. A single endpoint records
/// every transaction type: players may place a BET on their own wallet (identity always
/// taken from the token and a supplied player id must match it) and administrators may
/// record a WIN for any player.
/// </summary>
[ApiController]
[Route("api/v1/wallets")]
public sealed class WalletsController(
    WalletService wallets,
    IAuthorizationService authorization) : ControllerBase
{
    [HttpPost("transactions")]
    [Authorize]
    [ProducesResponseType<WalletTransactionResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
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

    [HttpGet("me")]
    [Authorize(Policy = AuthorizationPolicies.PlayerOnly)]
    [ProducesResponseType<IReadOnlyList<WalletResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMine(CancellationToken cancellationToken)
    {
        var result = await wallets.GetOwnWalletsAsync(User.GetSubjectId(), cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    [HttpGet("me/transactions")]
    [Authorize(Policy = AuthorizationPolicies.PlayerOnly)]
    [ProducesResponseType<IReadOnlyList<WalletTransactionResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMyTransactions(
        [FromQuery] string? currency,
        [FromQuery] int? take,
        CancellationToken cancellationToken)
    {
        var result = await wallets.GetOwnTransactionsAsync(User.GetSubjectId(), currency, take, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    [HttpGet("{playerId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType<IReadOnlyList<WalletResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetByPlayer(Guid playerId, CancellationToken cancellationToken)
    {
        var result = await wallets.GetWalletsAsync(playerId, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    [HttpGet("{playerId:guid}/transactions")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType<IReadOnlyList<WalletTransactionResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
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
    private IActionResult Transaction(Result<WalletTransactionResponse> result) =>
        result.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : result.ToProblemResult(this);

    private async Task<bool> IsAllowedAsync(string policy) =>
        (await authorization.AuthorizeAsync(User, policy)).Succeeded;
}
