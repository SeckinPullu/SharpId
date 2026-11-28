using System.ComponentModel.DataAnnotations;
using System.Net.Mail;

namespace SharpId.Application.Options;

public sealed class EmailOptions : IValidatableObject
{
    public const string SectionName = "Email";

    [EnumDataType(typeof(EmailProvider))]
    public EmailProvider Provider { get; set; } = EmailProvider.None;

    /// <summary>Keeps users who have not confirmed their email from signing in; needs a provider that sends.</summary>
    public bool RequireConfirmation { get; set; }

    public EmailFromOptions From { get; set; } = new();

    public SmtpOptions Smtp { get; set; } = new();

    [Range(typeof(TimeSpan), "01:00:00", "7.00:00:00")]
    public TimeSpan ConfirmationTokenLifetime { get; set; } = TimeSpan.FromHours(24);

    [Range(typeof(TimeSpan), "00:05:00", "1.00:00:00")]
    public TimeSpan PasswordResetTokenLifetime { get; set; } = TimeSpan.FromHours(1);

    public bool Enabled => Provider != EmailProvider.None;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (RequireConfirmation && !Enabled)
        {
            yield return new ValidationResult(
                "RequireConfirmation needs an email provider that sends, such as Smtp.", [nameof(RequireConfirmation), nameof(Provider)]);
        }

        if (!string.IsNullOrWhiteSpace(From.Address) && !MailAddress.TryCreate(From.Address.Trim(), out _))
        {
            yield return new ValidationResult("From:Address is not a valid email address.", [nameof(From)]);
        }

        if (From.Name is { } name && name.Any(char.IsControl))
        {
            yield return new ValidationResult("From:Name must not contain control characters.", [nameof(From)]);
        }

        if (Provider != EmailProvider.Smtp)
        {
            yield break;
        }

        if (string.IsNullOrWhiteSpace(From.Address))
        {
            yield return new ValidationResult("From:Address is required for the Smtp email provider.", [nameof(From)]);
        }

        if (string.IsNullOrWhiteSpace(Smtp.Host))
        {
            yield return new ValidationResult("Smtp:Host is required for the Smtp email provider.", [nameof(Smtp)]);
        }

        if (Smtp.Port is < 1 or > 65535)
        {
            yield return new ValidationResult("Smtp:Port must be between 1 and 65535.", [nameof(Smtp)]);
        }

        if (Smtp.Security is { } security && !Enum.IsDefined(security))
        {
            yield return new ValidationResult("Smtp:Security must be Auto, None, StartTls or SslOnConnect.", [nameof(Smtp)]);
        }
    }
}

public sealed class EmailFromOptions
{
    public string? Address { get; set; }

    /// <summary>The sender's display name; left out, it is the branding name.</summary>
    public string? Name { get; set; }
}

public sealed class SmtpOptions
{
    private const int ImplicitTlsPort = 465;

    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    /// <summary>Signs in to the server when set.</summary>
    public string? Username { get; set; }

    public string? Password { get; set; }

    /// <summary>Left out, STARTTLS, or TLS from the start on port 465; a setting always wins.</summary>
    public SmtpSecurity? Security { get; set; }

    public SmtpSecurity ResolvedSecurity => Security ?? (Port == ImplicitTlsPort ? SmtpSecurity.SslOnConnect : SmtpSecurity.StartTls);
}

/// <summary>How the SMTP connection is encrypted; Auto uses TLS on port 465 and STARTTLS elsewhere only when the server offers it.</summary>
public enum SmtpSecurity
{
    Auto,
    None,
    StartTls,
    SslOnConnect,
}
