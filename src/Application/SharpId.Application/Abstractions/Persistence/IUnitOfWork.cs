namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Saves the changes tracked by repositories as one transaction.</summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Forgets every tracked entity and its unsaved changes, so reads that follow a failed save see the database again.</summary>
    void DiscardChanges();
}
