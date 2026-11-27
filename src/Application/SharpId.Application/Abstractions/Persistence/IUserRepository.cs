using SharpId.Application.Common;
using SharpId.Application.Users;
using SharpId.Domain.Entities;

namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Data access for users.</summary>
public interface IUserRepository : IRepository<User>
{
    /// <summary>Finds a user by email through its blind index, ignoring case and surrounding spaces.</summary>
    Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>Finds the user holding the token with this hash.</summary>
    Task<User?> FindByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default);

    /// <summary>Finds a user with their roles loaded, tracked so role changes can be saved.</summary>
    Task<User?> FindWithRolesAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>A page of users in Id order that match the filter.</summary>
    Task<Page<User>> ListAsync(UserFilter filter, PageRequest page, CancellationToken cancellationToken = default);
}
