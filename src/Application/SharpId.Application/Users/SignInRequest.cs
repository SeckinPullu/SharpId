namespace SharpId.Application.Users;

public sealed record SignInRequest(string? Email, string? Password);
