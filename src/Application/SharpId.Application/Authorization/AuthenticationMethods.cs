namespace SharpId.Application.Authorization;

/// <summary>The <c>amr</c> values (RFC 8176) a session and its id_token can carry.</summary>
public static class AuthenticationMethods
{
    public const string Pwd = "pwd";
    public const string Otp = "otp";
    public const string Mfa = "mfa";

    public static IReadOnlyList<string> Password { get; } = [Pwd];

    /// <summary>A password and a code from the authenticator.</summary>
    public static IReadOnlyList<string> PasswordAndAuthenticator { get; } = [Pwd, Otp, Mfa];

    /// <summary>A password and a recovery code.</summary>
    public static IReadOnlyList<string> PasswordAndRecoveryCode { get; } = [Pwd, Mfa];
}
