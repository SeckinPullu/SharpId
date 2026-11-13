using FluentValidation;

namespace SharpId.Application.Users;

internal sealed class RegisterUserRequestValidator : AbstractValidator<RegisterUserRequest>
{
    public RegisterUserRequestValidator()
    {
        RuleFor(request => request.Email).ValidEmail();

        RuleFor(request => request.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Enter a password.")
            .Length(PasswordPolicy.MinLength, PasswordPolicy.MaxLength)
            .WithMessage($"Password must be {PasswordPolicy.MinLength} to {PasswordPolicy.MaxLength} characters long.")
            .DependentRules(() =>
            {
                RuleFor(request => request.Password!)
                    .Must(PasswordPolicy.HasUppercase).WithMessage("Password must contain an uppercase letter.")
                    .Must(PasswordPolicy.HasLowercase).WithMessage("Password must contain a lowercase letter.")
                    .Must(PasswordPolicy.HasDigit).WithMessage("Password must contain a digit.")
                    .Must(PasswordPolicy.HasSpecial).WithMessage("Password must contain a special character.");
            });

        RuleFor(request => request.ConfirmPassword)
            .Equal(request => request.Password).WithMessage("Passwords do not match.");
    }
}
