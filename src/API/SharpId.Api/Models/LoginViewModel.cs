using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace SharpId.Api.Models;

public sealed class LoginViewModel
{
    public string? Email { get; set; }

    public string? Password { get; set; }

    public string? ReturnUrl { get; set; }

    [BindNever]
    public bool RegistrationEnabled { get; set; }

    [BindNever]
    public bool PasswordResetEnabled { get; set; }

    /// <summary>The user just chose a new password and is asked to sign in with it.</summary>
    [BindNever]
    public bool PasswordReset { get; set; }

    /// <summary>The MFA challenge ended or went stale, so the user starts over.</summary>
    [BindNever]
    public bool SignInAgain { get; set; }
}
