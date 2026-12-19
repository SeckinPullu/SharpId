using SharpId.Domain.Entities;

namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Data access for the single secret rotation record.</summary>
public interface ISecretRotationRepository : IRepository<SecretRotation>
{
    /// <summary>The rotation record, tracked, or null before the first rotation run.</summary>
    Task<SecretRotation?> FindAsync(CancellationToken cancellationToken = default);
}
