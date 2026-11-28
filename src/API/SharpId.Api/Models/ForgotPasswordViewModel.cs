using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace SharpId.Api.Models;

public sealed class ForgotPasswordViewModel
{
    public string? Email { get; set; }

    [BindNever]
    public bool Sent { get; set; }
}
