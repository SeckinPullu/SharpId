namespace SharpId.Application.Authorization;

/// <summary>A claim about a user, released only for the scopes that cover it.</summary>
public sealed record UserClaim(string Type, string Value, UserClaimValueType ValueType = UserClaimValueType.String);

public enum UserClaimValueType
{
    String,
    Boolean,
    Integer,
}
