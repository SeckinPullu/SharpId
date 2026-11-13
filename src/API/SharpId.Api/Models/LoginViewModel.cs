using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace SharpId.Api.Models;

public sealed class LoginViewModel
{
    public string? Email { get; set; }

    public string? Password { get; set; }

    public string? ReturnUrl { get; set; }

    [BindNever]
    public bool RegistrationEnabled { get; set; }
}
