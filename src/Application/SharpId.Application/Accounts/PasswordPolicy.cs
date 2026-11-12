namespace SharpId.Application.Accounts;

/// <summary>Rules a new password must meet; sign-in checks only the maximum length.</summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;

    // Caps the work an attacker can force on PBKDF2 with one request.
    public const int MaxLength = 128;

    public static bool HasUppercase(string password) => password.Any(char.IsUpper);

    public static bool HasLowercase(string password) => password.Any(char.IsLower);

    public static bool HasDigit(string password) => password.Any(char.IsAsciiDigit);

    public static bool HasSpecial(string password) => password.Any(c => char.IsPunctuation(c) || char.IsSymbol(c));
}
