namespace SharpId.Application.Authorization;

/// <summary>A validated authorization request, reduced to what SharpId decides on.</summary>
public sealed record AuthorizationRequest
{
    public required string ClientId { get; init; }

    public required IReadOnlyCollection<string> Scopes { get; init; }

    /// <summary>The signed-in user, or null without a session.</summary>
    public UserSession? Session { get; init; }

    public bool PromptNone { get; init; }

    public bool PromptLogin { get; init; }

    public bool PromptConsent { get; init; }

    public TimeSpan? MaxAge { get; init; }
}

/// <summary>The user behind the session cookie and when they last entered their password.</summary>
public sealed record UserSession(Guid UserId, DateTimeOffset? AuthenticatedAt);
