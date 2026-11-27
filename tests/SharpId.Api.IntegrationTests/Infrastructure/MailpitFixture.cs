using System.Net.Http.Json;
using System.Text.Json.Serialization;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>A Mailpit server that SharpId sends to over SMTP and tests read back through its API.</summary>
public sealed class MailpitFixture : IAsyncLifetime
{
    private const int SmtpPort = 1025;
    private const int ApiPort = 8025;
    private static readonly TimeSpan DeliveryTimeout = TimeSpan.FromSeconds(30);

    private readonly IContainer _container = new ContainerBuilder("axllent/mailpit:v1.33")
        .WithPortBinding(SmtpPort, assignRandomHostPort: true)
        .WithPortBinding(ApiPort, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(ApiPort).ForPath("/api/v1/info")))
        .Build();

    private HttpClient? _api;

    /// <summary>Settings that send through this server without TLS.</summary>
    public (string Key, string Value)[] Settings(bool requireConfirmation) =>
    [
        ("Email:Provider", "Smtp"),
        ("Email:RequireConfirmation", requireConfirmation.ToString()),
        ("Email:From:Address", "no-reply@example.com"),
        ("Email:Smtp:Host", _container.Hostname),
        ("Email:Smtp:Port", _container.GetMappedPublicPort(SmtpPort).ToString(System.Globalization.CultureInfo.InvariantCulture)),
        ("Email:Smtp:Security", "None"),
    ];

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        _api = new HttpClient { BaseAddress = new Uri($"http://{_container.Hostname}:{_container.GetMappedPublicPort(ApiPort)}") };
    }

    public async ValueTask DisposeAsync()
    {
        _api?.Dispose();
        await _container.DisposeAsync();
    }

    /// <summary>Waits until a message with the subject reaches the address, then returns it.</summary>
    public async Task<MailpitMessage> WaitForAsync(string to, string subject, CancellationToken cancellationToken)
    {
        var api = _api ?? throw new InvalidOperationException("Mailpit has not started.");
        var deadline = DateTimeOffset.UtcNow + DeliveryTimeout;

        while (DateTimeOffset.UtcNow < deadline)
        {
            var found = await api.GetFromJsonAsync<MailpitSearch>(
                $"/api/v1/search?query={Uri.EscapeDataString($"to:\"{to}\" subject:\"{subject}\"")}", cancellationToken);

            if (found?.Messages is [var summary, ..])
            {
                return (await api.GetFromJsonAsync<MailpitMessage>($"/api/v1/message/{summary.Id}", cancellationToken))!;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
        }

        throw new TimeoutException($"No email with the subject '{subject}' arrived.");
    }

    private sealed record MailpitSearch([property: JsonPropertyName("messages")] IReadOnlyList<MailpitSummary>? Messages);

    private sealed record MailpitSummary([property: JsonPropertyName("ID")] string Id);
}

public sealed record MailpitMessage(
    [property: JsonPropertyName("Subject")] string Subject,
    [property: JsonPropertyName("From")] MailpitAddress From,
    [property: JsonPropertyName("Text")] string Text,
    [property: JsonPropertyName("HTML")] string Html);

public sealed record MailpitAddress(
    [property: JsonPropertyName("Name")] string Name,
    [property: JsonPropertyName("Address")] string Address);
