using SharpId.Domain.Entities;

namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Data access for user tokens outside their user, which only pruning needs.</summary>
public interface IUserTokenRepository : IRepository<UserToken>
{
    /// <summary>Up to <paramref name="take"/> tokens that expired before <paramref name="cutoff"/>, tracked for removal.</summary>
    Task<IReadOnlyList<UserToken>> ListExpiredBeforeAsync(DateTimeOffset cutoff, int take, CancellationToken cancellationToken = default);
}
