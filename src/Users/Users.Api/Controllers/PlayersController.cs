using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Users.Api.Extensions;
using Users.Application.Players;

namespace Users.Api.Controllers;

/// <summary>
/// Player profile endpoints. Identity for the /me routes is always taken from the
/// validated token's subject claim; the admin routes authorize by policy.
/// </summary>
[ApiController]
[Route("api/v1/players")]
public sealed class PlayersController(
    PlayerProfileService profiles,
    IValidator<CreatePlayerProfileRequest> createValidator,
    IValidator<UpdatePlayerProfileRequest> updateValidator) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.PlayerOnly)]
    [ProducesResponseType<PlayerProfileResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreatePlayerProfileRequest request, CancellationToken cancellationToken)
    {
        var validation = await ValidateAsync(createValidator, request, cancellationToken);
        if (validation is not null)
        {
            return validation;
        }

        var result = await profiles.CreateAsync(User.GetSubjectId(), request, cancellationToken);

        return result.IsSuccess
            ? CreatedAtAction(nameof(GetMine), null, result.Value)
            : result.ToProblemResult(this);
    }

    [HttpGet("me")]
    [Authorize(Policy = AuthorizationPolicies.PlayerOnly)]
    [ProducesResponseType<PlayerProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMine(CancellationToken cancellationToken)
    {
        var result = await profiles.GetBySubjectAsync(User.GetSubjectId(), cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    [HttpPut("me")]
    [Authorize(Policy = AuthorizationPolicies.PlayerOnly)]
    [ProducesResponseType<PlayerProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateMine(UpdatePlayerProfileRequest request, CancellationToken cancellationToken)
    {
        var validation = await ValidateAsync(updateValidator, request, cancellationToken);
        if (validation is not null)
        {
            return validation;
        }

        var result = await profiles.UpdateBySubjectAsync(User.GetSubjectId(), request, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    [HttpGet("{playerId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType<PlayerProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid playerId, CancellationToken cancellationToken)
    {
        var result = await profiles.GetByIdAsync(playerId, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    [HttpPut("{playerId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType<PlayerProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateById(Guid playerId, UpdatePlayerProfileRequest request, CancellationToken cancellationToken)
    {
        var validation = await ValidateAsync(updateValidator, request, cancellationToken);
        if (validation is not null)
        {
            return validation;
        }

        var result = await profiles.UpdateByIdAsync(playerId, request, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToProblemResult(this);
    }

    private async Task<IActionResult?> ValidateAsync<T>(
        IValidator<T> validator,
        T request,
        CancellationToken cancellationToken)
    {
        var validationResult = await validator.ValidateAsync(request, cancellationToken);
        if (validationResult.IsValid)
        {
            return null;
        }

        foreach (var failure in validationResult.Errors)
        {
            ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
        }

        return ValidationProblem(ModelState);
    }
}
