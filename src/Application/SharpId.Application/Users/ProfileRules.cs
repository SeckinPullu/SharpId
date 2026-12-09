using System.Text.RegularExpressions;
using FluentValidation;
using SharpId.Application.Common;

namespace SharpId.Application.Users;

internal static class ProfileRules
{
    public const int MaxNameLength = 100;

    // E.164: a plus, a country code that does not start with 0, and at most 15 digits in all.
    private const string PhonePattern = @"^\+[1-9]\d{1,14}\z";

    public static IRuleBuilderOptions<T, string?> PersonName<T>(
        this IRuleBuilderInitial<T, string?> rule, string label, string tooLongKey, string controlCharactersKey) =>
        rule
            .Must(name => name is null || name.Trim().Length <= MaxNameLength)
            .WithMessage($"{label} is at most {MaxNameLength} characters long.")
            .WithKey(tooLongKey, MaxNameLength)
            .Must(name => name is null || !name.Any(char.IsControl))
            .WithMessage($"{label} must not contain control characters.")
            .WithKey(controlCharactersKey);

    public static IRuleBuilderOptions<T, string?> PhoneNumber<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule
            .Must(phone => string.IsNullOrWhiteSpace(phone) || Regex.IsMatch(phone.Trim(), PhonePattern))
            .WithMessage("Enter the phone number in international form, such as +905551234567.")
            .WithKey(UserErrors.Keys.PhoneInvalid);
}
