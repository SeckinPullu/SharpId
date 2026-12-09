using MailKit.Net.Smtp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Email;
using SharpId.Application.Options;
using SharpId.Domain.Entities;
using SharpId.Infrastructure.Email;

namespace SharpId.Infrastructure.UnitTests.Email;

public sealed class EmailDeliveryServiceTests
{
    private const string Address = "ada@example.com";
    private const string Token = "secret-token-value";

    private readonly FakeTransport _transport = new();
    private readonly CapturingLogger<EmailDeliveryService> _logger = new();
    private readonly IOptions<EmailOptions> _options = Options.Create(new EmailOptions
    {
        Provider = EmailProvider.Smtp,
        From = { Address = "no-reply@example.com" },
        Smtp = { Host = "smtp.example.com" },
    });

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Queued_emails_are_rendered_and_handed_to_the_transport_in_order()
    {
        var queue = new EmailQueue(_options, NullLogger<EmailQueue>.Instance);
        using var service = Service(queue);

        await service.StartAsync(Cancellation);
        await queue.SendAsync(Email(UserTokenPurpose.EmailConfirmation), Cancellation);
        await queue.SendAsync(Email(UserTokenPurpose.PasswordReset), Cancellation);
        await _transport.WaitForAsync(2);
        await service.StopAsync(Cancellation);

        Assert.Equal(["Confirm your email for SharpId", "Choose a new password for SharpId"], _transport.Attempts.Select(message => message.Subject));
        Assert.All(_transport.Attempts, message => Assert.Equal(Address, message.To));
    }

    [Fact]
    public async Task A_failed_email_is_logged_as_a_warning_without_the_address_or_the_link()
    {
        var failure = new SmtpCommandException(
            SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, $"<{Address}>: Recipient address rejected");
        _transport.Failure = _ => failure;
        var email = Email(UserTokenPurpose.PasswordReset);

        await Service(new EmailQueue(_options, NullLogger<EmailQueue>.Instance)).DeliverAsync(email, Cancellation);

        var entry = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Null(entry.Exception);
        Assert.Contains(email.UserId.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.Contains("RecipientNotAccepted", entry.Message, StringComparison.Ordinal);
        Assert.All(_logger.Entries, logged =>
        {
            Assert.DoesNotContain(Address, logged.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Token, logged.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_failure_does_not_stop_the_next_email()
    {
        var queue = new EmailQueue(_options, NullLogger<EmailQueue>.Instance);
        _transport.Failure = message => message.Subject.StartsWith("Confirm", StringComparison.Ordinal) ? new IOException("connection refused") : null;
        using var service = Service(queue);

        await service.StartAsync(Cancellation);
        await queue.SendAsync(Email(UserTokenPurpose.EmailConfirmation), Cancellation);
        await queue.SendAsync(Email(UserTokenPurpose.PasswordReset), Cancellation);
        await _transport.WaitForAsync(2);
        await service.StopAsync(Cancellation);

        Assert.Contains(_logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("IOException", StringComparison.Ordinal));
        Assert.Contains(_logger.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("PasswordReset", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_queue_refuses_emails_while_email_is_off()
    {
        var queue = new EmailQueue(Options.Create(new EmailOptions()), NullLogger<EmailQueue>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await queue.SendAsync(Email(UserTokenPurpose.PasswordReset), Cancellation));
    }

    [Fact]
    public async Task A_full_queue_drops_the_new_email_and_warns_with_the_user_id_only()
    {
        var logger = new CapturingLogger<EmailQueue>();
        var queue = new EmailQueue(_options, logger, capacity: 1);
        var kept = Email(UserTokenPurpose.EmailConfirmation);
        var dropped = Email(UserTokenPurpose.PasswordReset);

        Assert.True(await queue.SendAsync(kept, Cancellation));
        Assert.False(await queue.SendAsync(dropped, Cancellation));

        Assert.True(queue.Reader.TryRead(out var read));
        Assert.Same(kept, read);
        Assert.False(queue.Reader.TryRead(out _));
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains(dropped.UserId.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Address, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_queue_holds_ten_thousand_emails() => Assert.Equal(10_000, EmailQueue.Capacity);

    [Theory]
    [InlineData(SmtpSecurity.Auto, MailKit.Security.SecureSocketOptions.Auto)]
    [InlineData(SmtpSecurity.None, MailKit.Security.SecureSocketOptions.None)]
    [InlineData(SmtpSecurity.StartTls, MailKit.Security.SecureSocketOptions.StartTls)]
    [InlineData(SmtpSecurity.SslOnConnect, MailKit.Security.SecureSocketOptions.SslOnConnect)]
    public void Smtp_security_maps_to_mailkit(SmtpSecurity security, MailKit.Security.SecureSocketOptions expected) =>
        Assert.Equal(expected, SmtpEmailSender.Security(security));

    private static AccountEmail Email(UserTokenPurpose purpose) => new(purpose, Guid.NewGuid(), Address, Token, "en");

    private EmailDeliveryService Service(EmailQueue queue) =>
        new(
            queue,
            new AccountEmailTemplates(
                Options.Create(new ServerOptions { Issuer = "https://auth.example.com" }),
                Options.Create(new BrandingOptions()),
                _options,
                Options.Create(new LocalizationOptions())),
            _transport,
            _options,
            _logger);

    /// <summary>Records every attempt and fails the ones <see cref="Failure"/> picks.</summary>
    private sealed class FakeTransport : IEmailTransport
    {
        private readonly List<EmailMessage> _attempts = [];
        private readonly SemaphoreSlim _attempted = new(0);

        public Func<EmailMessage, Exception?> Failure { get; set; } = _ => null;

        public IReadOnlyList<EmailMessage> Attempts
        {
            get
            {
                lock (_attempts)
                {
                    return [.. _attempts];
                }
            }
        }

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            lock (_attempts)
            {
                _attempts.Add(message);
            }

            _attempted.Release();

            return Failure(message) is { } failure ? Task.FromException(failure) : Task.CompletedTask;
        }

        public async Task WaitForAsync(int count)
        {
            for (var index = 0; index < count; index++)
            {
                Assert.True(await _attempted.WaitAsync(TimeSpan.FromSeconds(10), Cancellation));
            }
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        private readonly List<LogEntry> _entries = [];

        public IReadOnlyList<LogEntry> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_entries)
            {
                _entries.Add(new LogEntry(logLevel, formatter(state, exception), exception));
            }
        }
    }

    private sealed record LogEntry(LogLevel Level, string Message, Exception? Exception);
}
