using Microsoft.EntityFrameworkCore;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;
using SharpId.Persistence.Context;

namespace SharpId.Persistence.Repositories;

internal sealed class LogEntryRepository(SharpIdDbContext dbContext) : Repository<LogEntry>(dbContext), ILogEntryRepository
{
    public async Task<IReadOnlyList<LogEntry>> ListOlderThanAsync(
        DateTimeOffset cutoff, int take, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);

        return await DbContext.Set<LogEntry>()
            .Where(entry => entry.Timestamp < cutoff)
            .OrderBy(entry => entry.Timestamp)
            .Take(take)
            .ToListAsync(cancellationToken);
    }
}
