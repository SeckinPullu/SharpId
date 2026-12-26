using System.Text;

namespace SharpId.Application.Authorization;

/// <summary>A validated authorization request, reduced to what SharpId decides on.</summary>
public sealed record AuthorizationRequest
{
    public required string ClientId { get; init; }

    public required IReadOnlyCollection<string> Scopes { get; init; }

    /// <summary>The one resource the tokens are for, or null when the client named none.</summary>
    public string? Resource { get; init; }

    /// <summary>The validated redirect URI, or null when the client named none because it has only one.</summary>
    public string? RedirectUri { get; init; }

    /// <summary>The signed-in user, or null without a session.</summary>
    public UserSession? Session { get; init; }

    public RequestedPrompts Prompts { get; init; }

    public TimeSpan? MaxAge { get; init; }
}

/// <summary>The <c>prompt</c> values of an authorization request that SharpId acts on.</summary>
public readonly record struct RequestedPrompts(bool None, bool Login, bool Consent);

/// <summary>The user behind the session cookie, when they last signed in, the security stamp they signed in with and how they proved who they are.</summary>
public sealed record UserSession(Guid UserId, DateTimeOffset? AuthenticatedAt, string SecurityStamp)
{
    /// <summary>How the user proved who they are when the session began.</summary>
    public IReadOnlyList<string> Amr { get; init; } = AuthenticationMethods.Password;

    // Leaves the stamp out of ToString, since it is security state.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"UserId = {UserId}, AuthenticatedAt = {AuthenticatedAt}");

        return true;
    }

    /// <summary>True when the password was entered longer than <paramref name="maxAge"/> ago, or at an unknown time.</summary>
    public bool IsOlderThan(TimeSpan maxAge, DateTimeOffset now) => AuthenticatedAt is not { } authenticatedAt || now - authenticatedAt > maxAge;

    /// <summary>True when <paramref name="subject"/> names this session's user.</summary>
    public bool HasSubject(string? subject) => SubjectIdentifier.Parse(subject) == UserId;
}
