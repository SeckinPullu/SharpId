using FluentValidation;
using SharpId.Domain.Entities;

namespace SharpId.Application.Accounts;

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

internal static class EmailRules
{
    public static IRuleBuilderOptions<T, string?> ValidEmail<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Enter an email address.")
            .Must(email => email!.Trim().Length <= User.MaxEmailLength)
            .WithMessage($"Email must be at most {User.MaxEmailLength} characters long.")
            .EmailAddress().WithMessage("Enter a valid email address.");
}
