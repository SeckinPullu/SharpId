using FluentValidation;
using SharpId.Application.Common;
using SharpId.Domain.Entities;

namespace SharpId.Application.Roles;

internal sealed class RoleRequestValidator : AbstractValidator<RoleRequest>
{
    public RoleRequestValidator()
    {
        RuleFor(request => request.Name)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithErrorCode(RoleErrors.InvalidCode).WithMessage("Enter a role name.")
            .Matches(NameRules.RolePattern).WithErrorCode(RoleErrors.InvalidCode)
            .WithMessage($"A role name is 1 to {Role.NameMaxLength} lowercase letters, digits, dots, colons, hyphens or underscores, starting with a letter or digit.");

        RuleFor(request => request.Description)
            .MaximumLength(Role.DescriptionMaxLength).WithErrorCode(RoleErrors.InvalidCode)
            .WithMessage($"A description is at most {Role.DescriptionMaxLength} characters long.");
    }
}
