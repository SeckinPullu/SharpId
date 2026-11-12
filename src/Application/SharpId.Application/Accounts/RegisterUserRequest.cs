namespace SharpId.Application.Accounts;

public sealed record RegisterUserRequest(string? Email, string? Password, string? ConfirmPassword);
