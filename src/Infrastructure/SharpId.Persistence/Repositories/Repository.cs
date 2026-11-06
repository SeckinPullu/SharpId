using SharpId.Application.Abstractions.Persistence;
using SharpId.Persistence.Context;

namespace SharpId.Persistence.Repositories;

internal sealed class Repository<TEntity>(SharpIdDbContext dbContext) : IRepository<TEntity>
    where TEntity : class
{
    public async Task<TEntity?> FindByIdAsync(object id, CancellationToken cancellationToken = default) =>
        await dbContext.Set<TEntity>().FindAsync([id], cancellationToken);

    public async Task AddAsync(TEntity entity, CancellationToken cancellationToken = default) =>
        await dbContext.Set<TEntity>().AddAsync(entity, cancellationToken);

    public void Remove(TEntity entity) => dbContext.Set<TEntity>().Remove(entity);
}
