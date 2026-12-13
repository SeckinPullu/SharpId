using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Email;
using SharpId.Application.Options;
using SharpId.Domain.Entities;
using SharpId.Infrastructure.Email;

namespace SharpId.Infrastructure.UnitTests.Email;

public sealed partial class AccountEmailTemplatesTests
{
    private const string Token = "abc_DEF-123";

    [Fact]
    public void A_confirmation_names_the_brand_and_links_to_the_confirm_page_with_the_token_only()
    {
        var message = Templates("Acme ID").Render(Email(UserTokenPurpose.EmailConfirmation));

        Assert.Equal("ada@example.com", message.To);
        Assert.Equal("Confirm your email for Acme ID", message.Subject);
        Assert.Contains("https://auth.example.com/account/confirm-email?token=abc_DEF-123", message.TextBody, StringComparison.Ordinal);
        Assert.Contains("href=\"https://auth.example.com/account/confirm-email?token=abc_DEF-123\"", message.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("The link expires in 24 hours.", message.TextBody, StringComparison.Ordinal);
        Assert.Contains("<html lang=\"en\">", message.HtmlBody, StringComparison.Ordinal);
    }

    [Fact]
    public void A_password_reset_links_to_the_reset_page_and_states_its_lifetime()
    {
        var message = Templates("Acme ID").Render(Email(UserTokenPurpose.PasswordReset));

        Assert.Equal("Choose a new password for Acme ID", message.Subject);
        Assert.Contains("https://auth.example.com/account/reset-password?token=abc_DEF-123", message.TextBody, StringComparison.Ordinal);
        Assert.Contains("The link expires in 1 hour.", message.HtmlBody, StringComparison.Ordinal);
    }

    [Fact]
    public void A_turkish_confirmation_is_written_in_turkish_with_the_brand_unsuffixed()
    {
        var message = Templates("Acme ID").Render(Email(UserTokenPurpose.EmailConfirmation, "tr"));

        Assert.Equal("E-posta adresinizi doğrulayın · Acme ID", message.Subject);
        Assert.Contains("Bu bağlantıyı açarak Acme ID hesabınızın e-posta adresini doğrulayın:", message.TextBody, StringComparison.Ordinal);
        Assert.Contains("https://auth.example.com/account/confirm-email?token=abc_DEF-123", message.TextBody, StringComparison.Ordinal);
        Assert.Contains("Bağlantı 24 saat boyunca geçerlidir.", message.TextBody, StringComparison.Ordinal);
        Assert.Contains("<html lang=\"tr\">", message.HtmlBody, StringComparison.Ordinal);
    }

    [Fact]
    public void A_turkish_password_reset_states_its_lifetime_in_turkish()
    {
        var message = Templates("Acme ID").Render(Email(UserTokenPurpose.PasswordReset, "tr-TR"));

        Assert.Equal("Yeni bir parola belirleyin · Acme ID", message.Subject);
        Assert.Contains("Bağlantı 1 saat boyunca geçerlidir.", message.TextBody, StringComparison.Ordinal);
        Assert.Contains("<html lang=\"tr\">", message.HtmlBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("de-DE")]
    [InlineData("not a culture")]
    public void An_unsupported_culture_falls_back_to_the_default_culture(string culture)
    {
        var message = Templates("Acme ID", defaultCulture: "tr").Render(Email(UserTokenPurpose.PasswordReset, culture));

        Assert.Equal("Yeni bir parola belirleyin · Acme ID", message.Subject);
    }

    [Fact]
    public void The_html_body_encodes_the_brand()
    {
        var message = Templates("<Acme & Co>").Render(Email(UserTokenPurpose.EmailConfirmation));

        Assert.Contains("&lt;Acme &amp; Co&gt;", message.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("<Acme", message.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("<Acme & Co>", message.TextBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("00:05:00", "en", "5 minutes")]
    [InlineData("00:01:00", "en", "1 minute")]
    [InlineData("01:00:00", "en", "1 hour")]
    [InlineData("1.00:00:00", "en", "24 hours")]
    [InlineData("01:30:00", "en", "90 minutes")]
    [InlineData("7.00:00:00", "en", "7 days")]
    [InlineData("00:05:00", "tr", "5 dakika")]
    [InlineData("00:01:00", "tr", "1 dakika")]
    [InlineData("01:00:00", "tr", "1 saat")]
    [InlineData("1.00:00:00", "tr", "24 saat")]
    [InlineData("7.00:00:00", "tr", "7 gün")]
    public void Lifetimes_read_as_people_say_them(string lifetime, string culture, string expected) =>
        Assert.Equal(
            expected,
            AccountEmailTemplates.Describe(TimeSpan.Parse(lifetime, CultureInfo.InvariantCulture), CultureInfo.GetCultureInfo(culture)));

    [Fact]
    public void A_rendered_message_keeps_the_address_and_link_out_of_its_text_form()
    {
        var text = Templates("SharpId").Render(Email(UserTokenPurpose.PasswordReset)).ToString();

        Assert.DoesNotContain("ada@example.com", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_english_text_has_a_turkish_text_with_the_same_placeholders()
    {
        var english = Texts(CultureInfo.InvariantCulture);
        var turkish = Texts(CultureInfo.GetCultureInfo("tr"));

        Assert.NotEmpty(english);
        Assert.Equal(english.Keys.Order(StringComparer.Ordinal), turkish.Keys.Order(StringComparer.Ordinal));
        Assert.All(english.Values.Concat(turkish.Values), value => Assert.False(string.IsNullOrWhiteSpace(value)));
        Assert.All(english, entry => Assert.Equal(Placeholders(entry.Value), Placeholders(turkish[entry.Key])));
    }

    private static Dictionary<string, string> Texts(CultureInfo culture) =>
        EmailText.ResourceManager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!
            .Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!);

    private static string[] Placeholders(string text) =>
        [.. Placeholder().Matches(text).Select(match => match.Value).Distinct().Order(StringComparer.Ordinal)];

    private static AccountEmail Email(UserTokenPurpose purpose, string culture = "en") =>
        new(purpose, Guid.NewGuid(), "ada@example.com", Token, culture);

    private static AccountEmailTemplates Templates(string brand, string defaultCulture = "en") =>
        new(
            Options.Create(new ServerOptions { Issuer = "https://auth.example.com" }),
            Options.Create(new BrandingOptions { Name = brand }),
            Options.Create(new EmailOptions()),
            Options.Create(new LocalizationOptions { DefaultCulture = defaultCulture }));

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholder();
}
