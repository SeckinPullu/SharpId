namespace SharpId.Application.Abstractions.Email;

/// <summary>Sends account emails; delivery happens in the background, so a failure is logged and never reaches the caller.</summary>
public interface IEmailSender
{
    /// <summary>False when the email was dropped instead of queued, which the sender has already logged.</summary>
    ValueTask<bool> SendAsync(AccountEmail email, CancellationToken cancellationToken = default);
}
