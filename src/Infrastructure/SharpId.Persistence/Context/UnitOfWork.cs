using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharpId.Application.Abstractions.Persistence;

namespace SharpId.Persistence.Context;

internal sealed class UnitOfWork(SharpIdDbContext dbContext) : IUnitOfWork
{
    private const int SqlServerDuplicateKey = 2601;
    private const int SqlServerUniqueConstraint = 2627;

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ConcurrencyConflictException("The save would overwrite a change made since the entity was read.", exception);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception.InnerException))
        {
            throw new UniqueConstraintViolationException("The save would duplicate a unique value.", exception);
        }
    }

    public void DiscardChanges() => dbContext.ChangeTracker.Clear();

    private static bool IsUniqueViolation(Exception? exception) => exception
        is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
        or SqlException { Number: SqlServerDuplicateKey or SqlServerUniqueConstraint };
}
