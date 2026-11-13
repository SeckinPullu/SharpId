using SharpId.Domain.Entities;

namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Data access for users.</summary>
public interface IUserRepository : IRepository<User>
{
    /// <summary>Finds a user by email through its blind index, ignoring case and surrounding spaces.</summary>
    Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken = default);
}
