using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Users.Api.Extensions;
using Users.Application.Players;

namespace Users.Api.Controllers;

/// <summary>
/// Player profile endpoints.
/// </summary>
/// <remarks>
/// The identity for the <c>/me</c> routes is always taken from the validated token's subject claim, never from
/// the request body, so a caller can only read or change their own profile. Routes that address a player by id
/// require the <c>admin</c> role. Creating a profile also publishes the <c>PlayerRegistered</c> event through the
/// transactional outbox, which is what triggers wallet provisioning in the Wallet service.
/// </remarks>
[ApiController]
[Route("api/v1/players")]
public sealed class PlayersController(
    PlayerProfileService profiles,
    IValidator<CreatePlayerProfileRequest> createValidator,
    IValidator<UpdatePlayerProfileRequest> updateValidator,
    ILogger<PlayersController> logger) : ControllerBase
{
    /// <summary>Creates the authenticated player's profile. Player only.</summary>
    /// <remarks>
    /// The profile is bound to the access token's subject claim. The player row and a `PlayerRegistered` outbox
    /// message are written in a single transaction; the outbox publisher then emits the event, and the Wallet
    /// service provisions USD, EUR and BTC wallets asynchronously (usually within a few seconds).
    ///
    /// One profile per account: a second call for the same subject returns `player_profile_exists`.
    ///
    /// Requires the `player` role.
    /// </remarks>
    /// <response code="201">Profile created. Wallets are provisioned asynchronously afterwards.</response>
    /// <response code="400">
    /// The request failed validation (display name or email), or a domain rule was violated
    /// (`domain_rule_violation`).
    /// </response>
    /// <response code="401">Missing, expired or invalid bearer token.</response>
    /// <response code="403">The token does not carry the `player` role.</response>
    /// <response code="409">A profile already exists for this account (`player_profile_exists`).</response>
    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.PlayerOnly)]
    [ProducesResponseType<PlayerProfileResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreatePlayerProfileRequest request, CancellationToken cancellationToken)
    {
        var validation = await ValidateAsync(createValidator, nameof(Create), request, cancellationToken);
        if (validation is not null)
        {
            return validation;
        }

        var result = await profiles.CreateAsync(User.GetSubjectId(), request, cancellationToken);

        return result.IsSuccess
            ? CreatedAtAction(nameof(GetMine), null, result.Value)
            : result.ToProblemResult(this);
    }

    /// <summary>Returns the authenticated player's profile. Player only.</summary>
    /// <remarks>Requires the `player` role. Returns `player_not_found` until the profile has been created.</remarks>
    /// <response code="200">The caller's profile.</response>
    /// <response code="401">Missing, expired or invalid bearer token.</response>
    /// <response code="403">The token does not carry the `player` role.</response>
    /// <response code="404">No profile exists for this account (`player_not_found`).</response>
    [HttpGet("me")]
    [Authorize(Policy = AuthorizationPolicies.PlayerOnly)]
    [ProducesResponseType<PlayerProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMine(CancellationToken cancellationToken)
    {
        var result = await profiles.GetBySubjectAsync(User.GetSubjectId(), cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    /// <summary>Updates the authenticated player's profile. Player only.</summary>
    /// <remarks>
    /// Both fields are replaced; partial updates are not supported. The subject claim decides which profile is
    /// updated. Requires the `player` role.
    /// </remarks>
    /// <response code="200">Profile updated.</response>
    /// <response code="400">
    /// The request failed validation (display name or email), or a domain rule was violated
    /// (`domain_rule_violation`).
    /// </response>
    /// <response code="401">Missing, expired or invalid bearer token.</response>
    /// <response code="403">The token does not carry the `player` role.</response>
    /// <response code="404">No profile exists for this account (`player_not_found`).</response>
    [HttpPut("me")]
    [Authorize(Policy = AuthorizationPolicies.PlayerOnly)]
    [ProducesResponseType<PlayerProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateMine(UpdatePlayerProfileRequest request, CancellationToken cancellationToken)
    {
        var validation = await ValidateAsync(updateValidator, nameof(UpdateMine), request, cancellationToken);
        if (validation is not null)
        {
            return validation;
        }

        var result = await profiles.UpdateBySubjectAsync(User.GetSubjectId(), request, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    /// <summary>Returns any player's profile by id. Admin only.</summary>
    /// <remarks>
    /// Back-office lookup by player id. Requires the `admin` role; a player token is rejected with 403 even when
    /// the id matches the caller.
    /// </remarks>
    /// <param name="playerId">Identifier of the player profile.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <response code="200">The requested profile.</response>
    /// <response code="401">Missing, expired or invalid bearer token.</response>
    /// <response code="403">The token does not carry the `admin` role.</response>
    /// <response code="404">No profile exists for this id (`player_not_found`).</response>
    [HttpGet("{playerId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType<PlayerProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid playerId, CancellationToken cancellationToken)
    {
        var result = await profiles.GetByIdAsync(playerId, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    /// <summary>Updates any player's profile by id. Admin only.</summary>
    /// <remarks>
    /// Both fields are replaced. Requires the `admin` role; a player token is rejected with 403.
    /// </remarks>
    /// <param name="playerId">Identifier of the player profile to update.</param>
    /// <param name="request">The new profile values.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <response code="200">Profile updated.</response>
    /// <response code="400">
    /// The request failed validation (display name or email), or a domain rule was violated
    /// (`domain_rule_violation`).
    /// </response>
    /// <response code="401">Missing, expired or invalid bearer token.</response>
    /// <response code="403">The token does not carry the `admin` role.</response>
    /// <response code="404">No profile exists for this id (`player_not_found`).</response>
    [HttpPut("{playerId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType<PlayerProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateById(Guid playerId, UpdatePlayerProfileRequest request, CancellationToken cancellationToken)
    {
        var validation = await ValidateAsync(updateValidator, nameof(UpdateById), request, cancellationToken);
        if (validation is not null)
        {
            return validation;
        }

        var result = await profiles.UpdateByIdAsync(playerId, request, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    private async Task<IActionResult?> ValidateAsync<T>(
        IValidator<T> validator,
        string operation,
        T request,
        CancellationToken cancellationToken)
    {
        var validationResult = await validator.ValidateAsync(request, cancellationToken);
        if (validationResult.IsValid)
        {
            return null;
        }

        logger.LogWarning(
            "Request validation failed for {Operation} (subject {SubjectId}): {ValidationErrors}",
            operation,
            User.FindFirst("sub")?.Value,
            validationResult.Errors.Select(failure => $"{failure.PropertyName}: {failure.ErrorMessage}").ToArray());

        foreach (var failure in validationResult.Errors)
        {
            ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
        }

        return ValidationProblem(ModelState);
    }
}
