namespace SharpId.Application.Authorization;

/// <summary>The OpenID Connect scopes SharpId supports, with the text shown on the consent page.</summary>
public static class StandardScopes
{
    public const string OpenId = "openid";
    public const string Profile = "profile";
    public const string Email = "email";
    public const string Phone = "phone";

    public static IReadOnlyList<string> All { get; } = [OpenId, Profile, Email, Phone];

    public static ScopeDescription Describe(string scope) => scope switch
    {
        OpenId => new(scope, "Know who you are when you sign in"),
        Profile => new(scope, "Your first and last name"),
        Email => new(scope, "Your email address"),
        Phone => new(scope, "Your phone number"),
        _ => new(scope, scope),
    };
}

public sealed record ScopeDescription(string Name, string Description);
