using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Infrastructure.ClientMetadata;

namespace SharpId.Infrastructure.UnitTests.ClientMetadata;

/// <summary>Runs the registered client as production does, except where a test answers in place of the network.</summary>
public sealed class ClientMetadataFetcherTests
{
    private static readonly Uri Url = new("https://client.example.com/oauth/client-metadata");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    [InlineData("[::ffff:127.0.0.1]")]
    public async Task The_guard_refuses_a_loopback_host_without_connecting(string host)
    {
        using var listener = new TcpListener(IPAddress.IPv6Any, 0);
        listener.Server.DualMode = true;
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var fetch = await FetchAsync(new Uri($"https://{host}:{port}/client"));

        Assert.Equal(ClientMetadataFetchOutcome.AddressRefused, fetch.Outcome);
        Assert.False(listener.Pending());
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("[64:ff9b::a9fe:a9fe]")]
    public async Task The_guard_refuses_private_and_wrapped_addresses(string host) =>
        Assert.Equal(ClientMetadataFetchOutcome.AddressRefused, (await FetchAsync(new Uri($"https://{host}/client"))).Outcome);

    [Fact]
    public void The_handler_goes_nowhere_but_the_checked_address()
    {
        using var handler = ClientMetadataRegistration.CreateHandler();

        Assert.NotNull(handler.ConnectCallback);
        Assert.False(handler.UseProxy);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.Null(handler.Credentials);
        Assert.Equal(DecompressionMethods.None, handler.AutomaticDecompression);
    }

    [Fact]
    public async Task The_request_asks_for_json_and_the_answer_keeps_its_cache_headers()
    {
        HttpRequestMessage? sent = null;
        var fetch = await FetchAsync(Url, request =>
        {
            sent = request;
            var response = Ok("{}");
            response.Headers.TryAddWithoutValidation("Cache-Control", "max-age=600, no-cache");
            response.Headers.TryAddWithoutValidation("Age", "60");
            response.Content.Headers.TryAddWithoutValidation("Expires", "Tue, 01 Dec 2026 12:00:00 GMT");

            return response;
        });

        Assert.Equal("application/json", Assert.Single(sent!.Headers.Accept).MediaType);
        Assert.Null(sent.Headers.Authorization);
        Assert.Equal(ClientMetadataFetchOutcome.Answered, fetch.Outcome);
        Assert.Equal(200, fetch.StatusCode);
        Assert.Equal("{}", Encoding.UTF8.GetString(fetch.Body.Span));
        Assert.True(fetch.Cache.NoCache);
        Assert.False(fetch.Cache.NoStore);
        Assert.Equal(TimeSpan.FromMinutes(10), fetch.Cache.MaxAge);
        Assert.Equal(TimeSpan.FromMinutes(1), fetch.Cache.Age);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero), fetch.Cache.Expires);
    }

    [Fact]
    public async Task Unreadable_cache_headers_never_extend_freshness()
    {
        var fetch = await FetchAsync(Url, _ =>
        {
            var response = Ok("{}");
            response.Headers.TryAddWithoutValidation("Cache-Control", "max-age=soon");
            response.Content.Headers.TryAddWithoutValidation("Expires", "0");

            return response;
        });

        // .NET reads an invalid Expires as a date long past, which RFC 9111 asks for.
        Assert.Null(fetch.Cache.MaxAge);
        Assert.Equal(DateTimeOffset.MinValue, fetch.Cache.Expires);
    }

    [Theory]
    [InlineData(ClientMetadataFetcher.MaxBodyBytes, ClientMetadataFetchOutcome.Answered)]
    [InlineData(ClientMetadataFetcher.MaxBodyBytes + 1, ClientMetadataFetchOutcome.TooLarge)]
    public async Task A_body_over_the_limit_is_refused(int bytes, ClientMetadataFetchOutcome outcome) =>
        Assert.Equal(outcome, (await FetchAsync(Url, _ => Ok(new string(' ', bytes)))).Outcome);

    [Fact]
    public async Task Only_a_200_answer_has_its_body_read()
    {
        var fetch = await FetchAsync(Url, _ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("gone") });

        Assert.Equal(404, fetch.StatusCode);
        Assert.True(fetch.Body.IsEmpty);
    }

    [Fact]
    public async Task A_failed_connection_is_unreachable() =>
        Assert.Equal(
            ClientMetadataFetchOutcome.Unreachable,
            (await FetchAsync(Url, _ => throw new HttpRequestException("no route", new SocketException()))).Outcome);

    [Fact]
    public async Task A_caller_that_cancels_gets_no_outcome()
    {
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        await using var provider = Services(_ => Ok("{}"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => provider.GetRequiredService<IClientMetadataFetcher>().FetchAsync(Url, canceled.Token));
    }

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static async Task<ClientMetadataFetch> FetchAsync(Uri url, Func<HttpRequestMessage, HttpResponseMessage>? answer = null)
    {
        await using var provider = Services(answer);

        return await provider.GetRequiredService<IClientMetadataFetcher>().FetchAsync(url, Cancellation);
    }

    private static ServiceProvider Services(Func<HttpRequestMessage, HttpResponseMessage>? answer)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddClientMetadataFetching();

        if (answer is not null)
        {
            services.AddHttpClient(ClientMetadataFetcher.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new AnsweringHandler(answer));
        }

        return services.BuildServiceProvider();
    }

    private sealed class AnsweringHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(answer(request));
        }
    }
}
