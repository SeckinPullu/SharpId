using FluentValidation;
using SharpId.Application.Common;

namespace SharpId.Application.Users;

internal sealed class RegisterUserRequestValidator : AbstractValidator<RegisterUserRequest>
{
    public RegisterUserRequestValidator()
    {
        RuleFor(request => request.Email).ValidEmail();

        RuleFor(request => request.Password).NewPassword();

        RuleFor(request => request.ConfirmPassword)
            .Equal(request => request.Password).WithMessage("Passwords do not match.").WithKey(UserErrors.Keys.PasswordMismatch);
    }
}
