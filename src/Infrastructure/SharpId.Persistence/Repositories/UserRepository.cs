using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Common;
using SharpId.Application.Users;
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

        return await DbContext.Set<User>().SingleOrDefaultAsync(EmailEquals(email), cancellationToken);
    }

    public async Task<User?> FindByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tokenHash);

        return await DbContext.Set<User>().SingleOrDefaultAsync(user => user.Tokens.Any(token => token.TokenHash == tokenHash), cancellationToken);
    }

    // One query for both collections: a user has few roles and at most two tokens.
    public async Task<User?> FindWithRolesAsync(Guid id, CancellationToken cancellationToken = default) =>
        await DbContext.Set<User>().Include(user => user.Roles).AsSingleQuery().SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    // The tokens load with every user, so this joins two collections, both short.
    public async Task<User?> FindWithRecoveryCodesAsync(Guid id, CancellationToken cancellationToken = default) =>
        await DbContext.Set<User>().Include(user => user.RecoveryCodes).AsSingleQuery().SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    public async Task<bool> ReloadAsync(User user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);

        var entry = DbContext.Entry(user);
        await entry.ReloadAsync(cancellationToken);

        // Reloading a deleted row detaches the entity.
        return entry.State != EntityState.Detached;
    }

    public async Task<Page<User>> ListAsync(UserFilter filter, PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(page);

        var users = DbContext.Set<User>().AsNoTracking().IgnoreAutoIncludes();

        if (filter.Email is { } email)
        {
            users = users.Where(EmailEquals(email));
        }

        if (filter.Role is { } role)
        {
            users = users.Where(user => user.Roles.Any(held => held.Name == role));
        }

        var total = await users.CountAsync(cancellationToken);
        var items = await users.OrderBy(user => user.Id).Skip(page.Offset).Take(page.Limit).ToListAsync(cancellationToken);

        return new Page<User>(items, total);
    }

    private Expression<Func<User, bool>> EmailEquals(string email) =>
        BlindIndexExtensions.BlindIndexEquals<User>(DbContext.Model, indexer, nameof(User.Email), email);
}
