namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Basic data access shared by all entity repositories.</summary>
public interface IRepository<TEntity>
    where TEntity : class
{
    Task<TEntity?> FindByIdAsync(object id, CancellationToken cancellationToken = default);

    Task AddAsync(TEntity entity, CancellationToken cancellationToken = default);

    void Remove(TEntity entity);
}
