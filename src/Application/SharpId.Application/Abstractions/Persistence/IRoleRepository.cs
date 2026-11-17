using SharpId.Application.Common;
using SharpId.Domain.Entities;

namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Data access for roles.</summary>
public interface IRoleRepository : IRepository<Role>
{
    Task<Role?> FindByNameAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>A page of roles in name order.</summary>
    Task<Page<Role>> ListAsync(PageRequest page, CancellationToken cancellationToken = default);
}
