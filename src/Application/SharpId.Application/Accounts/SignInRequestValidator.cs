using FluentValidation;

namespace SharpId.Application.Accounts;

internal sealed class SignInRequestValidator : AbstractValidator<SignInRequest>
{
    public SignInRequestValidator()
    {
        RuleFor(request => request.Email).NotEmpty().WithMessage("Enter an email address.");

        RuleFor(request => request.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Enter a password.")
            .MaximumLength(PasswordPolicy.MaxLength).WithMessage(AccountErrors.InvalidCredentials.Message);
    }
}
