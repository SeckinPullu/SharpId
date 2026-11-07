using SharpId.Application.Abstractions.Persistence;

namespace SharpId.Persistence.Context;

internal sealed class UnitOfWork(SharpIdDbContext dbContext) : IUnitOfWork
{
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}
