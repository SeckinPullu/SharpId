namespace SharpId.Infrastructure.Email;

/// <summary>A rendered email with a plain-text and an HTML body.</summary>
internal sealed record EmailMessage(string To, string Subject, string TextBody, string HtmlBody)
{
    // The address and the bodies, which hold the link, stay out of logs and exception messages.
    public override string ToString() => $"{nameof(EmailMessage)} {{ Subject = {Subject} }}";
}
