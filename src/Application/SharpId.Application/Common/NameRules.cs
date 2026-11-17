namespace SharpId.Application.Common;

/// <summary>The shapes of names that reach tokens and URLs: client IDs, scopes, resources and roles.</summary>
internal static class NameRules
{
    // \z rather than $, which would also accept a trailing newline.
    public const string ClientIdPattern = @"^[a-z0-9][a-z0-9._-]{0,99}\z";
    public const string ScopePattern = @"^[a-z0-9][a-z0-9._:-]{0,99}\z";
    public const string ResourcePattern = ScopePattern;
    public const string RolePattern = @"^[a-z0-9][a-z0-9._:-]{0,63}\z";
}
