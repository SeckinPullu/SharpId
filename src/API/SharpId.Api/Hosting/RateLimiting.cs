using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using SharpId.Api.Localization;
using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Application.Options;

namespace SharpId.Api.Hosting;

/// <summary>Limits the account forms and the token endpoint per client IP with sliding windows.</summary>
internal static class RateLimiting
{
    /// <summary>The POSTs of the account forms, the MFA challenge and the security page, and the email validation helper.</summary>
    public const string AccountPolicy = "Account";

    public const string TokenPolicy = "Token";

    private const int SegmentsPerWindow = 6;
    private const int IPv6PrefixBytes = 8;

    public static IServiceCollection AddSharpIdRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(_ => { });
        services.AddSingleton<IClientMetadataFetchLimiter, ClientMetadataFetchLimiter>();
        services.AddOptions<RateLimiterOptions>()
            .Configure<IOptions<RateLimitingOptions>>((options, settings) =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = RejectAsync;
                AddPolicy(options, AccountPolicy, settings.Value.Enabled, settings.Value.Account);
                AddPolicy(options, TokenPolicy, settings.Value.Enabled, settings.Value.Token);
            });

        return services;
    }

    /// <summary>The partition of a client address, which groups IPv6 addresses by their /64 prefix.</summary>
    public static string PartitionKey(IPAddress? address)
    {
        // One IPv6 host usually owns a whole /64, so limiting single addresses would be no limit at all.
        if (address is null)
        {
            return string.Empty;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, IPv6PrefixBytes, bytes.Length - IPv6PrefixBytes);

        return new IPAddress(bytes) + "/64";
    }

    /// <summary>The sliding window of the caller's address, or no limit while limiting is off.</summary>
    public static RateLimitPartition<string> Partition(HttpContext context, bool enabled, RateLimitPolicyOptions policy)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Forwarded headers have already replaced the address with the client's when a trusted proxy sent it.
        var key = PartitionKey(context.Connection.RemoteIpAddress);

        return enabled
            ? RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = policy.PermitLimit,
                Window = policy.Window,
                SegmentsPerWindow = SegmentsPerWindow,
                QueueLimit = 0,
            })
            : RateLimitPartition.GetNoLimiter(key);
    }

    // Policies exist even while limiting is off, since the endpoints name them.
    private static void AddPolicy(RateLimiterOptions options, string name, bool enabled, RateLimitPolicyOptions policy) =>
        options.AddPolicy(name, context => Partition(context, enabled, policy));

    private static async ValueTask RejectAsync(OnRejectedContext rejected, CancellationToken cancellationToken)
    {
        var context = rejected.HttpContext;
        var policy = context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        var settings = context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
        var window = policy == TokenPolicy ? settings.Token.Window : settings.Account.Window;

        // The sliding window limiter gives no retry hint, and after a whole window every permit is back.
        context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(window.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RateLimiting).FullName!)
            .LogInformation("Rate limit {Policy} rejected a request to {Path}", policy, context.Request.Path);

        // The forms get a page; the JSON helper and the token endpoint, whose callers read no HTML, get an empty body.
        if (policy == AccountPolicy && context.Request.HasFormContentType)
        {
            var text = context.RequestServices.GetRequiredService<IStringLocalizer<UiText>>();
            await StandalonePage.WriteAsync(context, text["TooManyAttempts.Title"], text["TooManyAttempts.Text"], hint: null, cancellationToken);
        }
    }
}
