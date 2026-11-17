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

    public async Task<User?> FindWithRolesAsync(Guid id, CancellationToken cancellationToken = default) =>
        await DbContext.Set<User>().Include(user => user.Roles).SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    public async Task<Page<User>> ListAsync(UserFilter filter, PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(page);

        var users = DbContext.Set<User>().AsNoTracking();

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
