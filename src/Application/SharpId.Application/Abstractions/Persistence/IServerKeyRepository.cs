using SharpId.Domain.Entities;

namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Data access for the OpenID Connect server's signing and encryption keys.</summary>
public interface IServerKeyRepository : IRepository<ServerKey>
{
    Task<IReadOnlyList<ServerKey>> ListAsync(CancellationToken cancellationToken = default);
}
