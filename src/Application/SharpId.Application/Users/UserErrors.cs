using SharpId.Application.Common;

namespace SharpId.Application.Users;

public static class UserErrors
{
    public const string InvalidCode = "user.invalid";

    public static Error NotFound { get; } = new("user.not_found", "The user does not exist.", Kind: ErrorKind.NotFound);

    public static Error InvalidCredentials { get; } = new("user.invalid_credentials", "Invalid email or password.");

    public static Error EmailTaken { get; } =
        new("user.email_taken", "This email is already registered.", nameof(RegisterUserRequest.Email), ErrorKind.Conflict);

    public static Error RegistrationDisabled { get; } = new("user.registration_disabled", "Registration is disabled.");

    /// <summary>The same for an unknown, used, expired or mistyped token and for an inactive user.</summary>
    public static Error InvalidLink { get; } = new("user.invalid_link", "This link is invalid or has expired.");

    public static Error EmailDisabled { get; } =
        new("user.email_disabled", "Email delivery is off, so no email can be sent.", Kind: ErrorKind.Conflict);

    public static Error Inactive { get; } =
        new("user.inactive", "The user is inactive, so no link can be sent.", Kind: ErrorKind.Conflict);

    public static Error EmailAlreadyConfirmed { get; } =
        new("user.email_confirmed", "The email is already confirmed.", Kind: ErrorKind.Conflict);
}
