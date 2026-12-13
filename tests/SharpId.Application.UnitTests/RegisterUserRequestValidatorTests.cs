using SharpId.Application.Common;
using SharpId.Application.Users;

namespace SharpId.Application.UnitTests;

public sealed class RegisterUserRequestValidatorTests
{
    private const string ValidPassword = "Sharp-Id-2026";

    private static readonly RegisterUserRequestValidator Validator = new();

    [Theory]
    [InlineData("Abcdef1!")]
    [InlineData("Çok-gizli-parola-9")]
    [InlineData("Ünlü Şifre 1?")]
    public void Valid_passwords_pass(string password) =>
        Assert.True(Validator.Validate(new RegisterUserRequest("ada@example.com", password, password)).IsValid);

    [Theory]
    [InlineData("Abcde1!", "8 to 128")]
    [InlineData("abcdefg1!", "uppercase")]
    [InlineData("ABCDEFG1!", "lowercase")]
    [InlineData("Abcdefgh!", "digit")]
    [InlineData("Abcdefgh1", "special")]
    [InlineData("Abcdefg 1", "special")]
    [InlineData("Abcdefg١!", "digit")]
    public void Weak_passwords_fail_with_their_rule(string password, string message) =>
        Assert.Contains(
            Validator.Validate(new RegisterUserRequest("ada@example.com", password, password)).Errors,
            error => error.PropertyName == nameof(RegisterUserRequest.Password) && error.ErrorMessage.Contains(message, StringComparison.Ordinal));

    [Fact]
    public void Passwords_longer_than_the_maximum_fail()
    {
        var password = "Aa1!" + new string('x', PasswordPolicy.MaxLength - 3);

        Assert.False(Validator.Validate(new RegisterUserRequest("ada@example.com", password, password)).IsValid);
    }

    [Fact]
    public void Passwords_at_the_maximum_pass()
    {
        var password = "Aa1!" + new string('x', PasswordPolicy.MaxLength - 4);

        Assert.True(Validator.Validate(new RegisterUserRequest("ada@example.com", password, password)).IsValid);
    }

    [Fact]
    public void Mismatched_confirmation_fails() =>
        Assert.Contains(
            Validator.Validate(new RegisterUserRequest("ada@example.com", ValidPassword, ValidPassword + "x")).Errors,
            error => error.PropertyName == nameof(RegisterUserRequest.ConfirmPassword));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-email")]
    [InlineData("@example.com")]
    [InlineData("ada@")]
    public void Invalid_emails_fail(string? email) =>
        Assert.Contains(
            Validator.Validate(new RegisterUserRequest(email, ValidPassword, ValidPassword)).Errors,
            error => error.PropertyName == nameof(RegisterUserRequest.Email));

    [Fact]
    public void Emails_longer_than_the_limit_fail() =>
        Assert.Contains(
            Validator.Validate(new RegisterUserRequest(new string('a', 250) + "@example.com", ValidPassword, ValidPassword)).Errors,
            error => error.PropertyName == nameof(RegisterUserRequest.Email));

    [Fact]
    public async Task Failures_carry_the_ui_text_key_and_its_arguments_under_their_code()
    {
        var validator = new RegisterUserRequestValidator();

        var errors = Validation.ToErrors(await validator.ValidateAsync(new RegisterUserRequest("", "Ab1!", "other"), TestContext.Current.CancellationToken));

        var email = Assert.Single(errors, error => error.Field == nameof(RegisterUserRequest.Email));
        Assert.Equal(UserErrors.Keys.EmailRequired, email.Key);
        Assert.Equal("NotEmptyValidator", email.Code);
        var length = Assert.Single(errors, error => error.Field == nameof(RegisterUserRequest.Password));
        Assert.Equal(UserErrors.Keys.PasswordLength, length.Key);
        Assert.Equal(UserErrors.InvalidCode, length.Code);
        Assert.Equal([PasswordPolicy.MinLength, PasswordPolicy.MaxLength], length.Arguments);
        Assert.Equal("Password must be 8 to 128 characters long.", length.Message);
        Assert.Equal(UserErrors.Keys.PasswordMismatch, Assert.Single(errors, error => error.Field == nameof(RegisterUserRequest.ConfirmPassword)).Key);
    }
}
