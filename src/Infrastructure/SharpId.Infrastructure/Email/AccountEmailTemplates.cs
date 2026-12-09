using System.Globalization;
using System.Net;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Email;
using SharpId.Application.Options;
using SharpId.Domain.Entities;

namespace SharpId.Infrastructure.Email;

/// <summary>Writes the account emails in the culture they were asked in.</summary>
internal sealed class AccountEmailTemplates(
    IOptions<ServerOptions> server,
    IOptions<BrandingOptions> branding,
    IOptions<EmailOptions> email,
    IOptions<LocalizationOptions> localization)
{
    // The login UI serves these pages; the links carry the token and nothing else.
    internal const string ConfirmEmailPath = "account/confirm-email";
    internal const string ResetPasswordPath = "account/reset-password";

    public EmailMessage Render(AccountEmail message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var culture = localization.Value.Resolve(message.Culture);
        var brand = branding.Value.Name;

        return message.Purpose switch
        {
            UserTokenPurpose.EmailConfirmation => Compose(
                culture,
                message.To,
                "Confirmation",
                brand,
                Link(ConfirmEmailPath, message.Token),
                email.Value.ConfirmationTokenLifetime),
            UserTokenPurpose.PasswordReset => Compose(
                culture,
                message.To,
                "PasswordReset",
                brand,
                Link(ResetPasswordPath, message.Token),
                email.Value.PasswordResetTokenLifetime),
            _ => throw new ArgumentOutOfRangeException(nameof(message), message.Purpose, "Unknown email purpose."),
        };
    }

    /// <summary>A lifetime as people say it: whole days, whole hours or minutes.</summary>
    internal static string Describe(TimeSpan lifetime, CultureInfo culture) => lifetime switch
    {
        { TotalDays: > 1 } when lifetime.TotalDays % 1 == 0 => Count(culture, "Day", (int)lifetime.TotalDays),
        { TotalHours: >= 1 } when lifetime.TotalHours % 1 == 0 => Count(culture, "Hour", (int)lifetime.TotalHours),
        _ => Count(culture, "Minute", (int)lifetime.TotalMinutes),
    };

    private static EmailMessage Compose(CultureInfo culture, string to, string kind, string brand, string link, TimeSpan lifetime)
    {
        var subject = EmailText.Format(culture, $"{kind}.Subject", brand);
        var intro = EmailText.Format(culture, $"{kind}.Intro", brand);
        var action = EmailText.Format(culture, $"{kind}.Action");
        var outro = EmailText.Format(culture, $"{kind}.Outro");
        var expiry = EmailText.Format(culture, "Expiry", Describe(lifetime, culture));
        var text = string.Join("\n\n", intro, link, expiry, outro) + "\n";
        var html = $"""
            <!DOCTYPE html>
            <html lang="{Encode(culture.Name)}">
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

    private static string Count(CultureInfo culture, string unit, int count) =>
        EmailText.Format(culture, $"Lifetime.{unit}.{(count == 1 ? "One" : "Other")}", count);

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
