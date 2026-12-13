using FluentValidation;
using SharpId.Application.Common;

namespace SharpId.Application.Users;

public sealed record ForgotPasswordRequest(string? Email);

/// <summary>A new password chosen through the link of a password reset email.</summary>
public sealed record ResetPasswordRequest(string? Token, string? Password, string? ConfirmPassword);

internal sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator() => RuleFor(request => request.Email).ValidEmail();
}

internal sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(request => request.Password).NewPassword();

        RuleFor(request => request.ConfirmPassword)
            .Equal(request => request.Password).WithMessage("Passwords do not match.").WithKey(UserErrors.Keys.PasswordMismatch);
    }
}
