using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace SharpId.Api.Models;

public sealed class MfaChallengeViewModel
{
    /// <summary>An authenticator code of 6 digits or a recovery code.</summary>
    public string? Code { get; set; }

    /// <summary>Where the user was going, kept for the way back to the login page.</summary>
    [BindNever]
    public string? ReturnUrl { get; set; }

    /// <summary>The account is locked out, so the challenge is over and the page offers no form.</summary>
    [BindNever]
    public bool Locked { get; set; }
}
