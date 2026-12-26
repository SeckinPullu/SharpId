namespace SharpId.Application.ClientMetadata;

/// <summary>What SharpId keeps of a valid client metadata document.</summary>
public sealed record ClientMetadataDocument(string ClientName, IReadOnlyList<string> RedirectUris, bool IsNative)
{
    /// <summary>True when every redirect goes to the user's own computer, where any program could be the client.</summary>
    public bool RedirectsOnlyToLoopback => RedirectUris.All(uri => new Uri(uri, UriKind.Absolute).IsLoopback);
}
