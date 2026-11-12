using SharpId.Application.Common;

namespace SharpId.Application.Accounts;

public static class AccountErrors
{
    public static Error InvalidCredentials { get; } = new("account.invalid_credentials", "Invalid email or password.");

    public static Error EmailTaken { get; } =
        new("account.email_taken", "This email is already registered.", nameof(RegisterUserRequest.Email));

    public static Error RegistrationDisabled { get; } = new("account.registration_disabled", "Registration is disabled.");
}
