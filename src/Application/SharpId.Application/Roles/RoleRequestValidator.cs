using FluentValidation;
using SharpId.Application.Common;

namespace SharpId.Application.Roles;

internal sealed class RoleRequestValidator : AbstractValidator<RoleRequest>
{
    public const int MaxDescriptionLength = 1000;

    public RoleRequestValidator()
    {
        RuleFor(request => request.Name)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithErrorCode(RoleErrors.InvalidCode).WithMessage("Enter a role name.")
            .Matches(NameRules.RolePattern).WithErrorCode(RoleErrors.InvalidCode)
            .WithMessage("A role name is 1 to 64 lowercase letters, digits, dots, colons, hyphens or underscores, starting with a letter or digit.");

        RuleFor(request => request.Description)
            .MaximumLength(MaxDescriptionLength).WithErrorCode(RoleErrors.InvalidCode)
            .WithMessage($"A description is at most {MaxDescriptionLength} characters long.");
    }
}
