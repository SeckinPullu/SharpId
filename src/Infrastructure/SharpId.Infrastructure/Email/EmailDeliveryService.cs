using MailKit;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Email;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.Email;

/// <summary>Sends queued account emails one at a time; a failed email is logged and dropped, without a retry.</summary>
internal sealed class EmailDeliveryService(
    EmailQueue queue,
    AccountEmailTemplates templates,
    IEmailTransport transport,
    IOptions<EmailOptions> options,
    ILogger<EmailDeliveryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        try
        {
            await foreach (var email in queue.Reader.ReadAllAsync(stoppingToken))
            {
                await DeliverAsync(email, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    internal async Task DeliverAsync(AccountEmail email, CancellationToken cancellationToken)
    {
        try
        {
            await transport.SendAsync(templates.Render(email), cancellationToken);
            logger.LogInformation("Sent the {Purpose} email for user {UserId}", email.Purpose, email.UserId);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Not the exception itself: server replies such as a rejected recipient repeat the address.
            logger.LogWarning(
                "Sending the {Purpose} email for user {UserId} failed with {Failure}", email.Purpose, email.UserId, Describe(exception));
        }
    }

    private static string Describe(Exception exception) => exception switch
    {
        SmtpCommandException command => $"{nameof(SmtpCommandException)} {command.ErrorCode} ({(int)command.StatusCode})",
        SmtpProtocolException => nameof(SmtpProtocolException),
        ServiceNotAuthenticatedException => nameof(ServiceNotAuthenticatedException),
        _ => exception.GetType().Name,
    };
}
