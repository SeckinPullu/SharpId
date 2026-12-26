using SharpId.Application.Common;
using SharpId.Application.Scopes;

namespace SharpId.Application.Abstractions.Authorization;

/// <summary>Stores the scopes kept in the database, which are every scope except the OpenID Connect ones.</summary>
public interface IScopeRegistry
{
    Task<ScopeDto?> FindAsync(string name, CancellationToken cancellationToken = default);

    Task<Page<ScopeDto>> ListAsync(PageRequest page, CancellationToken cancellationToken = default);

    /// <summary>The stored scopes among <paramref name="names"/>, as they are now.</summary>
    Task<IReadOnlyList<ScopeDto>> FindManyAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken = default);

    /// <summary>True when a stored scope lists exactly this resource.</summary>
    Task<bool> HasResourceAsync(string resource, CancellationToken cancellationToken = default);

    /// <summary>False when a scope with the same name exists, including one created concurrently.</summary>
    Task<bool> TryCreateAsync(ScopeDto scope, CancellationToken cancellationToken = default);

    /// <summary>False when the scope is gone.</summary>
    Task<bool> UpdateAsync(ScopeDto scope, CancellationToken cancellationToken = default);

    /// <summary>False when the scope is gone.</summary>
    Task<bool> DeleteAsync(string name, CancellationToken cancellationToken = default);
}
