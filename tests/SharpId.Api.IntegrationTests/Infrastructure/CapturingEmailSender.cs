using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Application.Abstractions.Email;
using SharpId.Domain.Entities;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>Keeps the emails SharpId sends instead of delivering them, so a test can follow their links.</summary>
internal sealed class CapturingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<AccountEmail> _sent = new();

    /// <summary>Email settings that pass validation; nothing reaches the host, since this sender replaces delivery.</summary>
    public static (string Key, string Value)[] Settings(bool requireConfirmation = false) =>
    [
        ("Email:Provider", "Smtp"),
        ("Email:RequireConfirmation", requireConfirmation.ToString()),
        ("Email:From:Address", "no-reply@example.com"),
        ("Email:Smtp:Host", "smtp.invalid"),
    ];

    public IReadOnlyList<AccountEmail> Sent => [.. _sent];

    public void Register(IServiceCollection services) => services.AddSingleton<IEmailSender>(this);

    public ValueTask<bool> SendAsync(AccountEmail email, CancellationToken cancellationToken = default)
    {
        _sent.Enqueue(email);

        return ValueTask.FromResult(true);
    }

    /// <summary>The token of the latest email of the purpose sent to the address.</summary>
    public string LatestToken(string to, UserTokenPurpose purpose) =>
        Sent.Last(email => email.To == to && email.Purpose == purpose).Token;

    public int Count(string to, UserTokenPurpose purpose) => Sent.Count(email => email.To == to && email.Purpose == purpose);
}
