using SharpId.Application.Authorization;

namespace SharpId.Api.Models;

public sealed class ConsentViewModel
{
    public required string ClientName { get; init; }

    public required IReadOnlyList<ScopeDescription> Scopes { get; init; }

    /// <summary>The authorization request, posted back with the user's answer.</summary>
    public required IReadOnlyList<KeyValuePair<string, string?>> Parameters { get; init; }
}
