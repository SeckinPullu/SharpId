using SharpId.Domain.Entities;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Decides from their creation times which server keys are created, used and deleted.</summary>
internal sealed class ServerKeySchedule(TimeSpan retention)
{
    public static readonly TimeSpan RotationPeriod = TimeSpan.FromDays(90);

    /// <summary>How long a new signing key sits in JWKS before it signs, so resource servers caching JWKS pick it up first.</summary>
    public static readonly TimeSpan PublicationWindow = TimeSpan.FromDays(2);

    /// <summary>How long a retired key stays after its successor took over.</summary>
    public TimeSpan Retention { get; } = retention;

    /// <summary>Retired keys outlive the longest token they may have signed or encrypted, a refresh token, by a day.</summary>
    public static ServerKeySchedule ForRefreshTokenLifetime(TimeSpan refreshTokenLifetime) =>
        new(refreshTokenLifetime + TimeSpan.FromDays(1));

    /// <summary>The keys of a purpose with the one in use first, then the others newest first.</summary>
    public static IReadOnlyList<ServerKey> InUseOrder(IEnumerable<ServerKey> keys, ServerKeyPurpose purpose, DateTimeOffset now)
    {
        var newestFirst = NewestFirst(keys, purpose);

        if (newestFirst.Count == 0)
        {
            return [];
        }

        var active = Active(newestFirst, purpose, now);

        return [active, .. newestFirst.Where(key => key != active)];
    }

    /// <summary>True when no key of the purpose is fit for use, so a new one must be created and used at once.</summary>
    public static bool NeedsImmediateKey(IEnumerable<ServerKey> keys, ServerKeyPurpose purpose, DateTimeOffset now) =>
        !keys.Any(key => key.Purpose == purpose && !IsOverdue(key, now));

    /// <summary>True when the newest key of the purpose is old enough that its successor should be created now.</summary>
    public static bool NeedsSuccessor(IEnumerable<ServerKey> keys, ServerKeyPurpose purpose, DateTimeOffset now) =>
        NewestFirst(keys, purpose).FirstOrDefault() is not { } newest
        || newest.CreatedAt + RotationPeriod - Window(purpose) <= now;

    /// <summary>A new key one generation past the newest of its purpose; replicas creating it together collide on a unique constraint.</summary>
    public static ServerKey NextKey(IEnumerable<ServerKey> keys, ServerKeyPurpose purpose) =>
        ServerKeyMaterial.Generate(purpose, keys.Where(key => key.Purpose == purpose).Select(key => key.Generation).DefaultIfEmpty(0).Max() + 1);

    /// <summary>Retired keys whose successor has been in use longer than the retention.</summary>
    public IReadOnlyList<ServerKey> Expired(IEnumerable<ServerKey> keys, ServerKeyPurpose purpose, DateTimeOffset now)
    {
        var newestFirst = NewestFirst(keys, purpose);

        if (newestFirst.Count == 0)
        {
            return [];
        }

        var active = Active(newestFirst, purpose, now);

        // A successor created at once for an overdue key took over earlier than this, so the estimate errs on keeping keys.
        return [.. newestFirst
            .Select((key, index) => (Key: key, Successor: index == 0 ? null : newestFirst[index - 1]))
            .Where(pair => pair.Key.Generation < active.Generation
                && pair.Successor is { } successor
                && successor.CreatedAt + Window(purpose) + Retention <= now)
            .Select(pair => pair.Key)];
    }

    /// <summary>A key is overdue when it should have been replaced already, for example while a certificate was used instead.</summary>
    private static bool IsOverdue(ServerKey key, DateTimeOffset now) => key.CreatedAt + RotationPeriod + PublicationWindow <= now;

    private static ServerKey Active(List<ServerKey> newestFirst, ServerKeyPurpose purpose, DateTimeOffset now) =>
        newestFirst.FirstOrDefault(key => key.CreatedAt + Window(purpose) <= now && !IsOverdue(key, now))

        // Nothing has passed its window yet: the first key, or one created because the others were overdue.
        ?? newestFirst[0];

    // Encryption keys never leave the server, so a new one is used as soon as it exists.
    private static TimeSpan Window(ServerKeyPurpose purpose) =>
        purpose == ServerKeyPurpose.Signing ? PublicationWindow : TimeSpan.Zero;

    private static List<ServerKey> NewestFirst(IEnumerable<ServerKey> keys, ServerKeyPurpose purpose) =>
        [.. keys.Where(key => key.Purpose == purpose).OrderByDescending(key => key.Generation)];
}
