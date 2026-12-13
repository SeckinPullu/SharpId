using FluentValidation;
using SharpId.Application.Common;

namespace SharpId.Application.Users;

internal sealed class SignInRequestValidator : AbstractValidator<SignInRequest>
{
    public SignInRequestValidator()
    {
        RuleFor(request => request.Email).NotEmpty().WithMessage("Enter an email address.").WithKey(UserErrors.Keys.EmailRequired);

        RuleFor(request => request.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Enter a password.").WithKey(UserErrors.Keys.PasswordRequired)
            .MaximumLength(PasswordPolicy.MaxLength).WithMessage(UserErrors.InvalidCredentials.Message)
            .WithKey(UserErrors.InvalidCredentials.Code);
    }
}
