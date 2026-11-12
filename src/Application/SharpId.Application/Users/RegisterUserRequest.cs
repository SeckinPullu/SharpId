namespace SharpId.Application.Users;

public sealed record RegisterUserRequest(string? Email, string? Password, string? ConfirmPassword);
