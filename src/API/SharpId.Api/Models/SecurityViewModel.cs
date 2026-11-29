using Microsoft.AspNetCore.Mvc.ModelBinding;
using SharpId.Application.Users;

namespace SharpId.Api.Models;

/// <summary>The security page, whose forms for turning MFA off and for new recovery codes both take the password and a code.</summary>
public sealed class SecurityViewModel
{
    public string? Password { get; set; }

    public string? Code { get; set; }

    [BindNever]
    public bool Enabled { get; set; }

    [BindNever]
    public int RecoveryCodesLeft { get; set; }

    [BindNever]
    public bool RecoveryCodesLow { get; set; }

    [BindNever]
    public string? Notice { get; set; }

    public static SecurityViewModel From(MfaStatus status, string? notice = null) => new()
    {
        Enabled = status.Enabled,
        RecoveryCodesLeft = status.RecoveryCodesLeft,
        RecoveryCodesLow = status.RecoveryCodesLow,
        Notice = notice,
    };
}
