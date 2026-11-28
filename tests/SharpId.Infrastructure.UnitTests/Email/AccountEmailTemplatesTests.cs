using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Email;
using SharpId.Application.Options;
using SharpId.Domain.Entities;
using SharpId.Infrastructure.Email;

namespace SharpId.Infrastructure.UnitTests.Email;

public sealed class AccountEmailTemplatesTests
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
    public void The_html_body_encodes_the_brand()
    {
        var message = Templates("<Acme & Co>").Render(Email(UserTokenPurpose.EmailConfirmation));

        Assert.Contains("&lt;Acme &amp; Co&gt;", message.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("<Acme", message.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("<Acme & Co>", message.TextBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("00:05:00", "5 minutes")]
    [InlineData("00:01:00", "1 minute")]
    [InlineData("01:00:00", "1 hour")]
    [InlineData("1.00:00:00", "24 hours")]
    [InlineData("01:30:00", "90 minutes")]
    [InlineData("7.00:00:00", "7 days")]
    public void Lifetimes_read_as_people_say_them(string lifetime, string expected) =>
        Assert.Equal(expected, AccountEmailTemplates.Describe(TimeSpan.Parse(lifetime, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void A_rendered_message_keeps_the_address_and_link_out_of_its_text_form()
    {
        var text = Templates("SharpId").Render(Email(UserTokenPurpose.PasswordReset)).ToString();

        Assert.DoesNotContain("ada@example.com", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, text, StringComparison.Ordinal);
    }

    private static AccountEmail Email(UserTokenPurpose purpose) => new(purpose, Guid.NewGuid(), "ada@example.com", Token);

    private static AccountEmailTemplates Templates(string brand) =>
        new(
            Options.Create(new ServerOptions { Issuer = "https://auth.example.com" }),
            Options.Create(new BrandingOptions { Name = brand }),
            Options.Create(new EmailOptions()));
}
