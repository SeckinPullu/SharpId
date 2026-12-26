using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.ClientMetadata;

namespace SharpId.Infrastructure.ClientMetadata;

/// <summary>Fetches a document with one request that is bounded in time and size.</summary>
internal sealed class ClientMetadataFetcher(IHttpClientFactory clients, ILogger<ClientMetadataFetcher> logger) : IClientMetadataFetcher
{
    public const string HttpClientName = "ClientMetadata";
    public const int MaxBodyBytes = 5 * 1024;

    /// <summary>The limit for DNS, connecting, headers and body together.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public async Task<ClientMetadataFetch> FetchAsync(Uri url, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        try
        {
            using var client = clients.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            // Some hosts refuse requests that name no client.
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("SharpId", null));
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

            return await ReadAsync(response, timeout.Token);
        }
        catch (HttpRequestException exception) when (exception.InnerException is SpecialUseAddressException)
        {
            return new ClientMetadataFetch(ClientMetadataFetchOutcome.AddressRefused);
        }
        catch (Exception exception) when (
            exception is HttpRequestException or IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // The type and the inner message, such as a failed certificate, are what an operator needs; the caller logs the client.
            logger.LogInformation(
                "Fetching a client metadata document from {Host} failed: {Reason}",
                url.Authority,
                exception is OperationCanceledException ? "timeout" : (exception.InnerException ?? exception).Message);

            return new ClientMetadataFetch(ClientMetadataFetchOutcome.Unreachable);
        }
    }

    private static async Task<ClientMetadataFetch> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var answer = new ClientMetadataFetch(ClientMetadataFetchOutcome.Answered) { StatusCode = (int)response.StatusCode };

        if (response.StatusCode != HttpStatusCode.OK)
        {
            return answer;
        }

        // One byte more than allowed tells a full body from a longer one, whatever Content-Length claims.
        var buffer = new byte[MaxBodyBytes + 1];
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        var length = await body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);

        return length > MaxBodyBytes
            ? new ClientMetadataFetch(ClientMetadataFetchOutcome.TooLarge) { StatusCode = answer.StatusCode }
            : answer with { Body = buffer.AsMemory(0, length), Cache = CacheHeadersOf(response) };
    }

    private static HttpCacheHeaders CacheHeadersOf(HttpResponseMessage response) => new()
    {
        NoStore = response.Headers.CacheControl?.NoStore == true,
        NoCache = response.Headers.CacheControl?.NoCache == true,
        MaxAge = response.Headers.CacheControl?.MaxAge,
        Age = response.Headers.Age,
        Expires = response.Content.Headers.Expires,
        Date = response.Headers.Date,
    };
}
