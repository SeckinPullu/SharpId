using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;
using SharpId.Persistence.Context;

namespace SharpId.Persistence.Repositories;

internal sealed class SecretRotationRepository(SharpIdDbContext dbContext) : Repository<SecretRotation>(dbContext), ISecretRotationRepository
{
    public async Task<SecretRotation?> FindAsync(CancellationToken cancellationToken = default) =>
        await DbContext.Set<SecretRotation>().FindAsync([SecretRotation.SingletonId], cancellationToken);
}
