using System.Net;
using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Application.Abstractions.ClientMetadata;

namespace SharpId.Infrastructure.ClientMetadata;

public static class ClientMetadataRegistration
{
    private const int MaxResponseHeadersKilobytes = 16;

    /// <summary>Registers the only outbound HTTP client, which no setting can point at a special-use address.</summary>
    public static IServiceCollection AddClientMetadataFetching(this IServiceCollection services)
    {
        services.AddHttpClient(ClientMetadataFetcher.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(CreateHandler)
            .RemoveAllLoggers();
        services.AddSingleton<IClientMetadataFetcher, ClientMetadataFetcher>();

        return services;
    }

    internal static SocketsHttpHandler CreateHandler() => new()
    {
        ConnectCallback = PublicAddressConnector.ConnectAsync,
        ConnectTimeout = ClientMetadataFetcher.Timeout,

        // A proxy would resolve and connect in SharpId's place, out of reach of the address check.
        UseProxy = false,
        AllowAutoRedirect = false,
        UseCookies = false,
        Credentials = null,
        PreAuthenticate = false,
        AutomaticDecompression = DecompressionMethods.None,
        MaxResponseHeadersLength = MaxResponseHeadersKilobytes,
        MaxResponseDrainSize = 0,

        // Trace headers would tell other hosts about SharpId's own requests.
        ActivityHeadersPropagator = null,
    };
}
