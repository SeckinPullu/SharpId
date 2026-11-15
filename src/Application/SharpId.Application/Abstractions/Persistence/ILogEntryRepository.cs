using SharpId.Domain.Entities;

namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Data access for the log events the database sink stored.</summary>
public interface ILogEntryRepository : IRepository<LogEntry>
{
    /// <summary>Up to <paramref name="take"/> of the oldest entries written before <paramref name="cutoff"/>, tracked for removal.</summary>
    Task<IReadOnlyList<LogEntry>> ListOlderThanAsync(DateTimeOffset cutoff, int take, CancellationToken cancellationToken = default);
}
