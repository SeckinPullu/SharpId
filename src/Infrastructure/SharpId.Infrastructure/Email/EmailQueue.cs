using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Email;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.Email;

/// <summary>Holds account emails in memory until the delivery service sends them (ADR-0007).</summary>
internal sealed class EmailQueue : IEmailSender
{
    /// <summary>Bounds the memory a flood of requests can take while the mail server is slow or away.</summary>
    internal const int Capacity = 10_000;

    private readonly IOptions<EmailOptions> _options;
    private readonly ILogger<EmailQueue> _logger;
    private readonly Channel<AccountEmail> _channel;

    public EmailQueue(IOptions<EmailOptions> options, ILogger<EmailQueue> logger)
        : this(options, logger, Capacity)
    {
    }

    internal EmailQueue(IOptions<EmailOptions> options, ILogger<EmailQueue> logger, int capacity)
    {
        _options = options;
        _logger = logger;
        _channel = Channel.CreateBounded<AccountEmail>(new BoundedChannelOptions(capacity) { SingleReader = true });
    }

    public ChannelReader<AccountEmail> Reader => _channel.Reader;

    public ValueTask<bool> SendAsync(AccountEmail email, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(email);

        // Nothing reads the queue while email is off, so a write would only pile up.
        if (!_options.Value.Enabled)
        {
            throw new InvalidOperationException("Email is off, so no email can be sent.");
        }

        // A full queue drops the new email rather than holding the request; the user asks for another link.
        if (_channel.Writer.TryWrite(email))
        {
            return ValueTask.FromResult(true);
        }

        _logger.LogWarning("The email queue is full, so the {Purpose} email for user {UserId} was dropped", email.Purpose, email.UserId);

        return ValueTask.FromResult(false);
    }
}
