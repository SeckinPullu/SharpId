using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>An HTTPS server on this machine that answers for the hosts of client metadata URLs.</summary>
internal sealed class FakeMetadataHost : IAsyncDisposable
{
    public const string Host = "client.example.com";

    private readonly WebApplication _app;
    private readonly X509Certificate2 _certificate;
    private readonly ConcurrentDictionary<string, RequestDelegate> _answers = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _requests = [];

    private FakeMetadataHost(WebApplication app, X509Certificate2 certificate)
    {
        _app = app;
        _certificate = certificate;
        app.Run(context =>
        {
            var url = $"https://{context.Request.Host}{context.Request.Path}{context.Request.QueryString}";
            _requests.Enqueue(url);

            if (_answers.TryGetValue(url, out var answer))
            {
                return answer(context);
            }

            context.Response.StatusCode = StatusCodes.Status404NotFound;

            return Task.CompletedTask;
        });
    }

    /// <summary>Every URL asked for, in order.</summary>
    public IReadOnlyCollection<string> Requests => _requests;

    public int Port => new Uri(_app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()).Port;

    public static async Task<FakeMetadataHost> StartAsync()
    {
        var certificate = CreateCertificate();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
        var host = new FakeMetadataHost(builder.Build(), certificate);
        await host._app.StartAsync(TestContext.Current.CancellationToken);

        return host;
    }

    /// <summary>Sends SharpId's metadata requests here instead of to the public host, and trusts this server's certificate.</summary>
    // Everything else about the production handler stays: redirects, cookies, proxies and limits.
    public void Attach(IServiceCollection services) =>
        services.AddHttpClient("ClientMetadata").ConfigurePrimaryHttpMessageHandler((handler, _) =>
        {
            var sockets = (SocketsHttpHandler)handler;
            sockets.ConnectCallback = async (_, cancellationToken) =>
            {
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await socket.ConnectAsync(IPAddress.Loopback, Port, cancellationToken);

                return new NetworkStream(socket, ownsSocket: true);
            };
            sockets.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                certificate?.GetCertHashString() == _certificate.GetCertHashString();
        });

    public void Answer(string url, RequestDelegate answer) => _answers[url] = answer;

    public void Answer(string url, int status, string body = "", string? cacheControl = null) =>
        Answer(url, async context =>
        {
            context.Response.StatusCode = status;

            if (cacheControl is not null)
            {
                context.Response.Headers.CacheControl = cacheControl;
            }

            await context.Response.WriteAsync(body);
        });

    /// <summary>Publishes a valid document at the URL after applying the changes, where null removes a member.</summary>
    public void Publish(string url, params (string Name, object? Value)[] changes) => Answer(url, 200, Document(url, changes));

    public static string Document(string url, params (string Name, object? Value)[] changes)
    {
        var document = new JsonObject
        {
            ["client_id"] = url,
            ["client_name"] = "Example Assistant",
            ["redirect_uris"] = new JsonArray(OidcTestClient.RedirectUri),
            ["grant_types"] = new JsonArray("authorization_code", "refresh_token"),
            ["response_types"] = new JsonArray("code"),
            ["token_endpoint_auth_method"] = "none",
        };

        foreach (var (name, value) in changes)
        {
            document[name] = JsonSerializer.SerializeToNode(value);

            if (value is null)
            {
                document.Remove(name);
            }
        }

        return document.ToJsonString();
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        _certificate.Dispose();
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=" + Host, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        // TLS on Windows and macOS cannot use the key until it is imported again.
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), password: null);
    }
}
