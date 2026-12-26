using SharpId.Application.Abstractions.ClientMetadata;

namespace SharpId.Application.ClientMetadata;

/// <summary>Turns the document's HTTP cache headers into how long SharpId uses it without asking again.</summary>
internal static class ClientMetadataFreshness
{
    public static readonly TimeSpan Minimum = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan Maximum = TimeSpan.FromHours(24);

    public static TimeSpan LifetimeOf(HttpCacheHeaders headers, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(headers);

        if (headers.NoStore || headers.NoCache)
        {
            return Minimum;
        }

        // Max-age wins over Expires, and Age is the time the document already spent in a cache on the way (RFC 9111).
        var lifetime = headers.MaxAge ?? (headers.Expires - (headers.Date ?? now)) ?? TimeSpan.Zero;
        var remaining = lifetime - (headers.Age ?? TimeSpan.Zero);

        return remaining < Minimum ? Minimum : remaining > Maximum ? Maximum : remaining;
    }
}
