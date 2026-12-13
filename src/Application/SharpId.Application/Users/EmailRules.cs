using FluentValidation;
using SharpId.Application.Common;
using SharpId.Domain;

namespace SharpId.Application.Users;

internal static class EmailRules
{
    public static IRuleBuilderOptions<T, string?> ValidEmail<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Enter an email address.").WithKey(UserErrors.Keys.EmailRequired)
            .Must(email => email!.Trim().Length <= EmailAddress.MaxLength)
            .WithMessage($"Email must be at most {EmailAddress.MaxLength} characters long.")
            .WithKey(UserErrors.Keys.EmailTooLong, EmailAddress.MaxLength)
            .EmailAddress().WithMessage("Enter a valid email address.").WithKey(UserErrors.Keys.EmailInvalid);
}
