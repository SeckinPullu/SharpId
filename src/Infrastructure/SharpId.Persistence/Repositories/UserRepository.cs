using Microsoft.EntityFrameworkCore;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Abstractions.Security;
using SharpId.Domain.Entities;
using SharpId.Persistence.Context;
using SharpId.Persistence.Encryption;

namespace SharpId.Persistence.Repositories;

internal sealed class UserRepository(SharpIdDbContext dbContext, IBlindIndexer indexer)
    : Repository<User>(dbContext), IUserRepository
{
    public async Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(email);

        return await DbContext.Set<User>().SingleOrDefaultAsync(
            BlindIndexExtensions.BlindIndexEquals<User>(DbContext.Model, indexer, nameof(User.Email), email),
            cancellationToken);
    }
}
