namespace SharpId.Application.Abstractions.Authorization;

public enum ClientType
{
    /// <summary>A client that cannot keep a secret, such as a browser or mobile app, and relies on PKCE alone.</summary>
    Public,

    /// <summary>A client that authenticates at the token endpoint with its secret.</summary>
    Confidential,
}
