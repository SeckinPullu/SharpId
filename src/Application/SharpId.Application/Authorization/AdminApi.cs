namespace SharpId.Application.Authorization;

/// <summary>The reserved names behind the Admin API: its client, its scope and the resource its tokens are for.</summary>
public static class AdminApi
{
    public const string ClientId = "sharpid-admin";
    public const string ClientDisplayName = "SharpId Admin";
    public const string Scope = "sharpid.admin";
    public const string ScopeDisplayName = "SharpId Admin API";
    public const string Resource = "sharpid";

    /// <summary>Scope names SharpId keeps for itself.</summary>
    public const string ReservedScopePrefix = "sharpid.";
}
