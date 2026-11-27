namespace SharpId.Application.Abstractions.Security;

/// <summary>Creates the random tokens sent in account emails and the hashes stored for them.</summary>
public interface IUserTokenGenerator
{
    /// <summary>A new token for the link and the hash to store; the token itself is never stored.</summary>
    GeneratedUserToken Generate();

    /// <summary>The stored form of a token a user presents.</summary>
    string Hash(string token);
}

public sealed record GeneratedUserToken(string Token, string Hash)
{
    public override string ToString() => nameof(GeneratedUserToken);
}
