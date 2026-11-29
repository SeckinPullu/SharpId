using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace SharpId.Api.Models;

public sealed class EnableMfaViewModel
{
    /// <summary>Carries the secret, protected and bound to the user; nothing is stored until the code is right.</summary>
    public string? Ticket { get; set; }

    public string? Code { get; set; }

    [BindNever]
    public string DisplaySecret { get; set; } = string.Empty;

    [BindNever]
    public string QrSvg { get; set; } = string.Empty;
}
