using SharpId.Application.Common;

namespace SharpId.Application.Users;

public static class UserErrors
{
    public static Error InvalidCredentials { get; } = new("user.invalid_credentials", "Invalid email or password.");

    public static Error EmailTaken { get; } =
        new("user.email_taken", "This email is already registered.", nameof(RegisterUserRequest.Email));

    public static Error RegistrationDisabled { get; } = new("user.registration_disabled", "Registration is disabled.");
}
