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
        catch (DbUpdateException exception) when (IsUniqueViolation(exception.InnerException))
        {
            throw new UniqueConstraintViolationException("The save would duplicate a unique value.", exception);
        }
    }

    private static bool IsUniqueViolation(Exception? exception) => exception
        is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
        or SqlException { Number: SqlServerDuplicateKey or SqlServerUniqueConstraint };
}
