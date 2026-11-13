using Microsoft.EntityFrameworkCore;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;
using SharpId.Persistence.Context;

namespace SharpId.Persistence.Repositories;

internal sealed class ServerKeyRepository(SharpIdDbContext dbContext) : Repository<ServerKey>(dbContext), IServerKeyRepository
{
    public async Task<IReadOnlyList<ServerKey>> ListAsync(CancellationToken cancellationToken = default) =>
        await DbContext.Set<ServerKey>().AsNoTracking().OrderBy(key => key.Generation).ToListAsync(cancellationToken);
}
