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

    /// <summary>Finds a user with their recovery codes loaded, tracked so MFA changes can be saved; every MFA change needs it.</summary>
    Task<User?> FindWithRecoveryCodesAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Reads a tracked user again from the database, returning false when the user no longer exists.</summary>
    Task<bool> ReloadAsync(User user, CancellationToken cancellationToken = default);

    /// <summary>A page of users in Id order that match the filter.</summary>
    Task<Page<User>> ListAsync(UserFilter filter, PageRequest page, CancellationToken cancellationToken = default);
}
