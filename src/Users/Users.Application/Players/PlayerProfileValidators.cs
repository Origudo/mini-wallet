using FluentValidation;
using Users.Domain.Players;

namespace Users.Application.Players;

public sealed class CreatePlayerProfileRequestValidator : AbstractValidator<CreatePlayerProfileRequest>
{
    public CreatePlayerProfileRequestValidator()
    {
        RuleFor(request => request.DisplayName)
            .NotEmpty()
            .MaximumLength(Player.DisplayNameMaxLength);

        RuleFor(request => request.Email)
            .NotEmpty()
            .MaximumLength(Player.EmailMaxLength)
            .EmailAddress();
    }
}

public sealed class UpdatePlayerProfileRequestValidator : AbstractValidator<UpdatePlayerProfileRequest>
{
    public UpdatePlayerProfileRequestValidator()
    {
        RuleFor(request => request.DisplayName)
            .NotEmpty()
            .MaximumLength(Player.DisplayNameMaxLength);

        RuleFor(request => request.Email)
            .NotEmpty()
            .MaximumLength(Player.EmailMaxLength)
            .EmailAddress();
    }
}
