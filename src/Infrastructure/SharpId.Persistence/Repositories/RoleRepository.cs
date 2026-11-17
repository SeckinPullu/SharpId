using Microsoft.EntityFrameworkCore;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Common;
using SharpId.Domain.Entities;
using SharpId.Persistence.Context;

namespace SharpId.Persistence.Repositories;

internal sealed class RoleRepository(SharpIdDbContext dbContext) : Repository<Role>(dbContext), IRoleRepository
{
    public async Task<Role?> FindByNameAsync(string name, CancellationToken cancellationToken = default) =>
        await DbContext.Set<Role>().SingleOrDefaultAsync(role => role.Name == name, cancellationToken);

    public async Task<Page<Role>> ListAsync(PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        var roles = DbContext.Set<Role>().AsNoTracking();
        var items = await roles.OrderBy(role => role.Name).Skip(page.Offset).Take(page.Limit).ToListAsync(cancellationToken);

        return new Page<Role>(items, await roles.CountAsync(cancellationToken));
    }
}
