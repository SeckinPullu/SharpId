using SharpId.Application.Common;

namespace SharpId.Application.Users;

/// <summary>Whether MFA is on for a user and how many recovery codes remain.</summary>
public sealed record MfaStatus(bool Enabled, int RecoveryCodesLeft)
{
    /// <summary>The count at which the security page warns that few codes remain.</summary>
    public const int LowRecoveryCodes = 2;

    public bool RecoveryCodesLow => Enabled && RecoveryCodesLeft <= LowRecoveryCodes;
}

/// <summary>What the user needs to set up an authenticator: the secret to carry along, the secret to show, and its QR code as SVG.</summary>
public sealed record MfaEnrollment(string Secret, string DisplaySecret, string QrSvg)
{
    public override string ToString() => nameof(MfaEnrollment);
}

/// <summary>MFA is on: the recovery codes to show once, and the stamp the current session must carry from now on.</summary>
public sealed record MfaEnabled(IReadOnlyList<string> RecoveryCodes, string SecurityStamp)
{
    public override string ToString() => nameof(MfaEnabled);
}

/// <summary>MFA is off; the current session must carry the new stamp.</summary>
public sealed record MfaDisabled(string SecurityStamp)
{
    public override string ToString() => nameof(MfaDisabled);
}

/// <summary>Recovery codes that replaced the old ones, shown once.</summary>
public sealed record RecoveryCodeSet(IReadOnlyList<string> Codes)
{
    public override string ToString() => nameof(RecoveryCodeSet);
}

/// <summary>A user who passed the MFA challenge and the methods that proved it, for the session and the id_token.</summary>
public sealed record MfaSignIn(Guid UserId, string SecurityStamp, IReadOnlyList<string> Methods)
{
    public override string ToString() => $"{nameof(MfaSignIn)} {{ UserId = {UserId} }}";
}

public static class MfaErrors
{
    /// <summary>The session or the challenge no longer belongs to a user who can sign in, or its stamp is out of date.</summary>
    public static Error SignInAgain { get; } = new("mfa.sign_in_again", "Sign in again.");

    public static Error InvalidCode { get; } = new("mfa.invalid_code", "Invalid code.", "Code");

    public static Error InvalidPassword { get; } = new("mfa.invalid_password", "Invalid password.", "Password");

    public static Error TooManyAttempts { get; } = new("mfa.too_many_attempts", "Too many attempts. Try again later.");

    public static Error AlreadyEnabled { get; } = new("mfa.already_enabled", "Two-factor authentication is already on.", Kind: ErrorKind.Conflict);

    public static Error NotEnabled { get; } = new("mfa.not_enabled", "Two-factor authentication is off.", Kind: ErrorKind.Conflict);

    public static Error Conflict { get; } = new("mfa.conflict", "The account changed while saving. Try again.", Kind: ErrorKind.Conflict);
}
