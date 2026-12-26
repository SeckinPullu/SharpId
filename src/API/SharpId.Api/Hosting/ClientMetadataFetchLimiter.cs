using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Application.Options;

namespace SharpId.Api.Hosting;

/// <summary>Counts the fetches for metadata clients without a usable copy per client IP, like the limits on the forms.</summary>
internal sealed class ClientMetadataFetchLimiter(IOptions<RateLimitingOptions> settings, IHttpContextAccessor accessor)
    : IClientMetadataFetchLimiter, IDisposable
{
    private readonly TimeSpan _window = settings.Value.ClientMetadata.Window;

    // The rate limiting middleware counts requests, and only the service knows whether one would fetch.
    private readonly PartitionedRateLimiter<HttpContext> _limiter = PartitionedRateLimiter.Create<HttpContext, string>(
        context => RateLimiting.Partition(context, settings.Value.Enabled, settings.Value.ClientMetadata));

    public bool TryAcquire(out TimeSpan retryAfter)
    {
        var context = accessor.HttpContext ?? throw new InvalidOperationException("Fetches are limited per request, and there is none.");
        using var lease = _limiter.AttemptAcquire(context);

        // The sliding window limiter gives no retry hint, and after a whole window every permit is back.
        retryAfter = lease.IsAcquired ? TimeSpan.Zero : _window;

        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
