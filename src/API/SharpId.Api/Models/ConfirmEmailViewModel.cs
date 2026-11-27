using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace SharpId.Api.Models;

public sealed class ConfirmEmailViewModel
{
    public string? Token { get; set; }

    [BindNever]
    public bool Confirmed { get; set; }
}
