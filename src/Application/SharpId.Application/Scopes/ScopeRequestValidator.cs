using FluentValidation;
using SharpId.Application.Authorization;
using SharpId.Application.Common;

namespace SharpId.Application.Scopes;

internal sealed class ScopeRequestValidator : AbstractValidator<ScopeRequest>
{
    public const int MaxDisplayNameLength = 200;
    public const int MaxDescriptionLength = 1000;

    public ScopeRequestValidator()
    {
        RuleFor(request => request.Name)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithErrorCode(ScopeErrors.InvalidCode).WithMessage("Enter a scope name.")
            .Matches(NameRules.ScopePattern).WithErrorCode(ScopeErrors.InvalidCode)
            .WithMessage("A scope name is 1 to 100 lowercase letters, digits, dots, colons, hyphens or underscores, starting with a letter or digit.")
            .Must(name => !ScopeService.IsBuiltIn(name!) && !name!.StartsWith(AdminApi.ReservedScopePrefix, StringComparison.Ordinal))
            .WithErrorCode(ScopeErrors.Reserved.Code).WithMessage($"Built-in scope names and names starting with {AdminApi.ReservedScopePrefix} are reserved.");

        RuleFor(request => request.DisplayName)
            .MaximumLength(MaxDisplayNameLength).WithErrorCode(ScopeErrors.InvalidCode)
            .WithMessage($"A display name is at most {MaxDisplayNameLength} characters long.");

        RuleFor(request => request.Description)
            .MaximumLength(MaxDescriptionLength).WithErrorCode(ScopeErrors.InvalidCode)
            .WithMessage($"A description is at most {MaxDescriptionLength} characters long.");

        RuleForEach(request => request.Resources)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithErrorCode(ScopeErrors.InvalidCode).WithMessage("A resource cannot be empty.")
            .Matches(NameRules.ResourcePattern).WithErrorCode(ScopeErrors.InvalidCode)
            .WithMessage("A resource is 1 to 100 lowercase letters, digits, dots, colons, hyphens or underscores, starting with a letter or digit.")
            .NotEqual(AdminApi.Resource).WithErrorCode(ScopeErrors.Reserved.Code).WithMessage("The resource is reserved for the Admin API.");
    }
}
