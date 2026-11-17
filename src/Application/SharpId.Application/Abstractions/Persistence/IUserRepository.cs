using SharpId.Application.Common;
using SharpId.Domain.Entities;

namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Data access for users.</summary>
public interface IUserRepository : IRepository<User>
{
    /// <summary>Finds a user by email through its blind index, ignoring case and surrounding spaces.</summary>
    Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>Finds a user with their roles loaded, tracked so role changes can be saved.</summary>
    Task<User?> FindWithRolesAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>A page of users in Id order, narrowed to an exact email and to holders of a role when given.</summary>
    Task<Page<User>> ListAsync(string? email, string? role, PageRequest page, CancellationToken cancellationToken = default);
}
