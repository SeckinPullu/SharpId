using FluentValidation;
using FluentValidation.Results;

namespace SharpId.Application.Users;

internal static class PasswordRules
{
    private const string WeakPasswordCode = "user.weak_password";

    /// <summary>The policy every new password meets, whether the user or an admin chooses it.</summary>
    public static IRuleBuilderOptionsConditions<T, string?> NewPassword<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule.Custom((password, context) =>
        {
            // Every unmet requirement is reported at once, so the form can list them together.
            foreach (var problem in Problems(password))
            {
                context.AddFailure(new ValidationFailure(context.PropertyPath, problem) { ErrorCode = WeakPasswordCode });
            }
        });

    private static IEnumerable<string> Problems(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            yield return "Enter a password.";
            yield break;
        }

        if (password.Length is < PasswordPolicy.MinLength or > PasswordPolicy.MaxLength)
        {
            yield return $"Password must be {PasswordPolicy.MinLength} to {PasswordPolicy.MaxLength} characters long.";
            yield break;
        }

        if (!PasswordPolicy.HasUppercase(password))
        {
            yield return "Password must contain an uppercase letter.";
        }

        if (!PasswordPolicy.HasLowercase(password))
        {
            yield return "Password must contain a lowercase letter.";
        }

        if (!PasswordPolicy.HasDigit(password))
        {
            yield return "Password must contain a digit.";
        }

        if (!PasswordPolicy.HasSpecial(password))
        {
            yield return "Password must contain a special character.";
        }
    }
}
