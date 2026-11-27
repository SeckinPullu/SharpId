using System.Globalization;
using System.Net;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Email;
using SharpId.Application.Options;
using SharpId.Domain.Entities;

namespace SharpId.Infrastructure.Email;

/// <summary>The English account emails; Slice 11 localizes them.</summary>
internal sealed class AccountEmailTemplates(
    IOptions<ServerOptions> server,
    IOptions<BrandingOptions> branding,
    IOptions<EmailOptions> email)
{
    // The login UI serves these pages; the links carry the token and nothing else.
    internal const string ConfirmEmailPath = "account/confirm-email";
    internal const string ResetPasswordPath = "account/reset-password";

    public EmailMessage Render(AccountEmail message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var brand = branding.Value.Name;

        return message.Purpose switch
        {
            UserTokenPurpose.EmailConfirmation => Compose(
                message.To,
                $"Confirm your email for {brand}",
                $"Confirm the email address of your {brand} account by opening this link:",
                "Confirm your email",
                Link(ConfirmEmailPath, message.Token),
                email.Value.ConfirmationTokenLifetime,
                "If you did not create an account, you can ignore this email."),
            UserTokenPurpose.PasswordReset => Compose(
                message.To,
                $"Choose a new password for {brand}",
                $"Someone asked to choose a new password for your {brand} account. If it was you, open this link:",
                "Choose a password",
                Link(ResetPasswordPath, message.Token),
                email.Value.PasswordResetTokenLifetime,
                "If you did not ask for this, you can ignore this email; nothing changes until the link is used."),
            _ => throw new ArgumentOutOfRangeException(nameof(message), message.Purpose, "Unknown email purpose."),
        };
    }

    /// <summary>A lifetime as people say it: whole days, whole hours or minutes.</summary>
    internal static string Describe(TimeSpan lifetime) => lifetime switch
    {
        { TotalDays: > 1 } when lifetime.TotalDays % 1 == 0 => Plural((int)lifetime.TotalDays, "day"),
        { TotalHours: >= 1 } when lifetime.TotalHours % 1 == 0 => Plural((int)lifetime.TotalHours, "hour"),
        _ => Plural((int)lifetime.TotalMinutes, "minute"),
    };

    private static EmailMessage Compose(
        string to, string subject, string intro, string action, string link, TimeSpan lifetime, string outro)
    {
        var expiry = $"The link expires in {Describe(lifetime)}.";
        var text = string.Join("\n\n", intro, link, expiry, outro) + "\n";
        var html = $"""
            <!DOCTYPE html>
            <html lang="en">
            <body style="font-family: system-ui, sans-serif; line-height: 1.5;">
            <p>{Encode(intro)}</p>
            <p><a href="{Encode(link)}">{Encode(action)}</a></p>
            <p>{Encode(expiry)}</p>
            <p>{Encode(outro)}</p>
            </body>
            </html>
            """;

        return new EmailMessage(to, subject, text, html);
    }

    private string Link(string path, string token) =>
        new Uri(new Uri(server.Value.Issuer!, UriKind.Absolute), $"{path}?token={Uri.EscapeDataString(token)}").AbsoluteUri;

    private static string Plural(int count, string unit) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {unit}{(count == 1 ? string.Empty : "s")}");

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
