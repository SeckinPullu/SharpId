using FluentValidation;
using FluentValidation.Results;
using SharpId.Application.Common;

namespace SharpId.Application.Users;

internal static class PasswordRules
{
    /// <summary>The policy every new password meets, whether the user or an admin chooses it.</summary>
    public static IRuleBuilderOptionsConditions<T, string?> NewPassword<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule.Custom((password, context) =>
        {
            // Every unmet requirement is reported at once, so the form can list them together.
            foreach (var (message, text) in Problems(password))
            {
                context.AddFailure(new ValidationFailure(context.PropertyPath, message) { ErrorCode = UserErrors.InvalidCode, CustomState = text });
            }
        });

    private static IEnumerable<(string Message, ErrorText Text)> Problems(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            yield return ("Enter a password.", new(UserErrors.Keys.PasswordRequired, []));
            yield break;
        }

        if (password.Length is < PasswordPolicy.MinLength or > PasswordPolicy.MaxLength)
        {
            yield return (
                $"Password must be {PasswordPolicy.MinLength} to {PasswordPolicy.MaxLength} characters long.",
                new(UserErrors.Keys.PasswordLength, [PasswordPolicy.MinLength, PasswordPolicy.MaxLength]));
            yield break;
        }

        if (!PasswordPolicy.HasUppercase(password))
        {
            yield return ("Password must contain an uppercase letter.", new(UserErrors.Keys.PasswordUppercase, []));
        }

        if (!PasswordPolicy.HasLowercase(password))
        {
            yield return ("Password must contain a lowercase letter.", new(UserErrors.Keys.PasswordLowercase, []));
        }

        if (!PasswordPolicy.HasDigit(password))
        {
            yield return ("Password must contain a digit.", new(UserErrors.Keys.PasswordDigit, []));
        }

        if (!PasswordPolicy.HasSpecial(password))
        {
            yield return ("Password must contain a special character.", new(UserErrors.Keys.PasswordSpecial, []));
        }
    }
}
