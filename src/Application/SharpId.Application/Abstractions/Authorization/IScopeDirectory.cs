namespace SharpId.Application.Abstractions.Authorization;

/// <summary>Reads the scopes the consent page describes, without exposing the protocol library.</summary>
public interface IScopeDirectory
{
    /// <summary>Null for an unknown scope.</summary>
    Task<ScopeInfo?> FindAsync(string name, CancellationToken cancellationToken = default);
}

public sealed record ScopeInfo(string Name, string? DisplayName, string? Description);
