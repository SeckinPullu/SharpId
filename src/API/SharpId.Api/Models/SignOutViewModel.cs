namespace SharpId.Api.Models;

public sealed class SignOutViewModel
{
    /// <summary>The end session request, posted back once the user confirms.</summary>
    public required IReadOnlyList<KeyValuePair<string, string?>> Parameters { get; init; }
}
