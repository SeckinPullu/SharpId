using FluentValidation;
using SharpId.Domain;

namespace SharpId.Application.Users;

internal static class EmailRules
{
    public static IRuleBuilderOptions<T, string?> ValidEmail<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Enter an email address.")
            .Must(email => email!.Trim().Length <= EmailAddress.MaxLength)
            .WithMessage($"Email must be at most {EmailAddress.MaxLength} characters long.")
            .EmailAddress().WithMessage("Enter a valid email address.");
}
