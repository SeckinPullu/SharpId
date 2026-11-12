using SharpId.Application.Abstractions.Persistence;
using SharpId.Persistence.Context;

namespace SharpId.Persistence.Repositories;

internal class Repository<TEntity>(SharpIdDbContext dbContext) : IRepository<TEntity>
    where TEntity : class
{
    protected SharpIdDbContext DbContext { get; } = dbContext;

    public async Task<TEntity?> FindByIdAsync(object id, CancellationToken cancellationToken = default) =>
        await DbContext.Set<TEntity>().FindAsync([id], cancellationToken);

    public async Task AddAsync(TEntity entity, CancellationToken cancellationToken = default) =>
        await DbContext.Set<TEntity>().AddAsync(entity, cancellationToken);

    public void Remove(TEntity entity) => DbContext.Set<TEntity>().Remove(entity);
}
