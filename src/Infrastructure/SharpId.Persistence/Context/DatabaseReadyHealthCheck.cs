using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace SharpId.Persistence.Context;

/// <summary>Reports ready only when the database is reachable and fully migrated.</summary>
internal sealed class DatabaseReadyHealthCheck(SharpIdDbContext dbContext) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var pendingMigrations = await dbContext.Database.GetPendingMigrationsAsync(cancellationToken);

        return pendingMigrations.Any()
            ? new HealthCheckResult(context.Registration.FailureStatus, "The database has pending migrations.")
            : HealthCheckResult.Healthy();
    }
}
