using Microsoft.EntityFrameworkCore;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;
using SharpId.Persistence.Context;

namespace SharpId.Persistence.Repositories;

internal sealed class UserTokenRepository(SharpIdDbContext dbContext) : Repository<UserToken>(dbContext), IUserTokenRepository
{
    public async Task<IReadOnlyList<UserToken>> ListExpiredBeforeAsync(
        DateTimeOffset cutoff, int take, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);

        return await DbContext.Set<UserToken>()
            .Where(token => token.ExpiresAt < cutoff)
            .OrderBy(token => token.ExpiresAt)
            .Take(take)
            .ToListAsync(cancellationToken);
    }
}
