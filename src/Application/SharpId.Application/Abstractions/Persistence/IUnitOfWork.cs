namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Saves the changes tracked by repositories as one transaction.</summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
