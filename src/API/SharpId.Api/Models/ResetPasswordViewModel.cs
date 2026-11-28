namespace SharpId.Api.Models;

public sealed class ResetPasswordViewModel
{
    public string? Token { get; set; }

    public string? Password { get; set; }

    public string? ConfirmPassword { get; set; }
}
