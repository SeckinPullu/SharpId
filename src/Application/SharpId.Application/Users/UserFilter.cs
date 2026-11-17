namespace SharpId.Application.Users;

/// <summary>Narrows a user list to an exact email and to the holders of a role; a null part matches everyone.</summary>
public sealed record UserFilter(string? Email = null, string? Role = null);
