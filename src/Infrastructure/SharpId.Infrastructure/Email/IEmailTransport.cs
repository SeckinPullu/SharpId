namespace SharpId.Infrastructure.Email;

/// <summary>Hands a rendered email to the mail server.</summary>
internal interface IEmailTransport
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
