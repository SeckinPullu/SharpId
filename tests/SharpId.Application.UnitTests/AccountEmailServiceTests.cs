using System.Globalization;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Email;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Common;
using SharpId.Application.Options;
using SharpId.Application.Users;
using SharpId.Domain.Entities;

namespace SharpId.Application.UnitTests;

public sealed class AccountEmailServiceTests
{
    private const string Email = "ada@example.com";
    private const string NewPassword = "Sharp-Id-2027";

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IEmailSender _sender = Substitute.For<IEmailSender>();
    private readonly IPasswordHasher _hasher = Substitute.For<IPasswordHasher>();
    private readonly IUserGrantStore _grants = Substitute.For<IUserGrantStore>();
    private readonly EmailOptions _options = new() { Provider = EmailProvider.Smtp };
    private readonly TestLogger<AccountEmailService> _logger = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));

    public AccountEmailServiceTests()
    {
        _hasher.Hash(Arg.Any<string>()).Returns(call => "hash:" + call.Arg<string>());
        _sender.SendAsync(Arg.Any<AccountEmail>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Resending_issues_a_new_confirmation_token_and_sends_it_after_the_save()
    {
        var user = Stored();

        await Service().ResendConfirmationAsync(user.Id, Cancellation);

        var token = Assert.Single(user.Tokens);
        Assert.Equal(UserTokenPurpose.EmailConfirmation, token.Purpose);
        Assert.Equal(_clock.Now + _options.ConfirmationTokenLifetime, token.ExpiresAt);
        Received.InOrder(() =>
        {
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
            _sender.SendAsync(new AccountEmail(UserTokenPurpose.EmailConfirmation, user.Id, Email, "token-1", CultureInfo.CurrentUICulture.Name), Arg.Any<CancellationToken>());
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Queued_is_logged_only_when_the_sender_queued_the_email(bool queued)
    {
        var user = Stored();
        _sender.SendAsync(Arg.Any<AccountEmail>(), Arg.Any<CancellationToken>()).Returns(queued);

        await Service().ResendConfirmationAsync(user.Id, Cancellation);

        Assert.Equal(queued, _logger.Entries.Any(entry => entry.Message.StartsWith("Queued", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Resending_waits_out_the_cooldown_per_user()
    {
        var user = Stored();
        var service = Service();

        await service.ResendConfirmationAsync(user.Id, Cancellation);
        _clock.Now += TimeSpan.FromSeconds(59);
        await service.ResendConfirmationAsync(user.Id, Cancellation);
        _clock.Now += TimeSpan.FromSeconds(1);
        await service.ResendConfirmationAsync(user.Id, Cancellation);

        await _sender.Received(2).SendAsync(Arg.Any<AccountEmail>(), Arg.Any<CancellationToken>());
        Assert.Equal(TestTokens.Hash("token-2"), Assert.Single(user.Tokens).TokenHash);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("inactive")]
    [InlineData("confirmed")]
    [InlineData("email off")]
    public async Task Resending_sends_nothing_to_a_user_who_needs_no_confirmation(string reason)
    {
        var user = Stored();
        var id = reason == "unknown" ? Guid.NewGuid() : user.Id;

        if (reason == "inactive")
        {
            user.Deactivate();
        }
        else if (reason == "confirmed")
        {
            user.ConfirmEmail();
        }
        else if (reason == "email off")
        {
            _options.Provider = EmailProvider.None;
        }

        await Service().ResendConfirmationAsync(id, Cancellation);

        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, Cancellation);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(Cancellation);
    }

    [Fact]
    public async Task Resending_sends_nothing_when_a_concurrent_request_issued_the_token_first()
    {
        var user = Stored();
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new UniqueConstraintViolationException());

        await Service().ResendConfirmationAsync(user.Id, Cancellation);

        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, Cancellation);
    }

    [Fact]
    public async Task Forgot_password_sends_a_reset_link_to_an_active_user()
    {
        var user = Stored();

        Assert.True((await Service().ForgotPasswordAsync(new ForgotPasswordRequest(" ADA@example.com "), Cancellation)).IsSuccess);

        Assert.Equal(_clock.Now + _options.PasswordResetTokenLifetime, Assert.Single(user.Tokens).ExpiresAt);
        await _sender.Received(1).SendAsync(
            new AccountEmail(UserTokenPurpose.PasswordReset, user.Id, Email, "token-1", CultureInfo.CurrentUICulture.Name), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Forgot_password_invites_a_user_without_a_password()
    {
        var user = Stored(User.Create(Email, passwordHash: null));

        await Service().ForgotPasswordAsync(new ForgotPasswordRequest(Email), Cancellation);

        await _sender.Received(1).SendAsync(Arg.Is<AccountEmail>(email => email.UserId == user.Id), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Forgot_password_answers_the_same_for_an_unknown_or_inactive_email_and_sends_nothing(bool known)
    {
        if (known)
        {
            Stored().Deactivate();
        }

        var result = await Service().ForgotPasswordAsync(new ForgotPasswordRequest(Email), Cancellation);

        Assert.True(result.IsSuccess);
        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, Cancellation);
    }

    [Fact]
    public async Task Forgot_password_waits_out_the_cooldown_and_still_answers_the_same()
    {
        Stored();
        var service = Service();

        await service.ForgotPasswordAsync(new ForgotPasswordRequest(Email), Cancellation);
        _clock.Now += TimeSpan.FromSeconds(30);
        var second = await service.ForgotPasswordAsync(new ForgotPasswordRequest(Email), Cancellation);

        Assert.True(second.IsSuccess);
        await _sender.Received(1).SendAsync(Arg.Any<AccountEmail>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Forgot_password_rejects_a_malformed_email_without_a_lookup()
    {
        var result = await Service().ForgotPasswordAsync(new ForgotPasswordRequest("not-an-email"), Cancellation);

        Assert.Contains(result.Errors, error => error.Field == nameof(ForgotPasswordRequest.Email));
        await _users.DidNotReceiveWithAnyArgs().FindByEmailAsync(default!, Cancellation);
    }

    [Fact]
    public async Task Forgot_password_is_refused_while_email_is_off()
    {
        _options.Provider = EmailProvider.None;

        Assert.Equal([UserErrors.EmailDisabled], (await Service().ForgotPasswordAsync(new ForgotPasswordRequest(Email), Cancellation)).Errors);
    }

    [Fact]
    public async Task Confirming_uses_the_token_up_and_confirms_the_email()
    {
        var user = WithToken(UserTokenPurpose.EmailConfirmation);

        var result = await Service().ConfirmEmailAsync("sent-token", Cancellation);

        Assert.True(result.IsSuccess);
        Assert.True(user.EmailConfirmed);
        Assert.Empty(user.Tokens);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("inactive")]
    [InlineData("reset token")]
    [InlineData("unknown")]
    public async Task Confirming_fails_with_the_same_error_for_every_unusable_link(string reason)
    {
        var user = WithToken(reason == "reset token" ? UserTokenPurpose.PasswordReset : UserTokenPurpose.EmailConfirmation);

        if (reason == "expired")
        {
            _clock.Now += _options.ConfirmationTokenLifetime;
        }
        else if (reason == "inactive")
        {
            user.Deactivate();
        }

        var result = await Service().ConfirmEmailAsync(reason == "unknown" ? "other-token" : "sent-token", Cancellation);

        Assert.Equal([UserErrors.InvalidLink], result.Errors);
        Assert.False(user.EmailConfirmed);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(Cancellation);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Confirming_without_a_token_fails_without_a_lookup(string? token)
    {
        Assert.Equal([UserErrors.InvalidLink], (await Service().ConfirmEmailAsync(token, Cancellation)).Errors);
        await _users.DidNotReceiveWithAnyArgs().FindByTokenHashAsync(default!, Cancellation);
    }

    [Fact]
    public async Task Confirming_fails_like_a_used_link_when_a_concurrent_request_used_it_first()
    {
        WithToken(UserTokenPurpose.EmailConfirmation);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());

        Assert.Equal([UserErrors.InvalidLink], (await Service().ConfirmEmailAsync("sent-token", Cancellation)).Errors);
    }

    [Fact]
    public async Task Resetting_sets_the_password_confirms_the_email_and_revokes_tokens_after_the_save()
    {
        var user = WithToken(UserTokenPurpose.PasswordReset);
        var stamp = user.SecurityStamp;

        var result = await Service().ResetPasswordAsync(new ResetPasswordRequest("sent-token", NewPassword, NewPassword), Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal("hash:" + NewPassword, user.PasswordHash);
        Assert.NotEqual(stamp, user.SecurityStamp);
        Assert.True(user.EmailConfirmed);
        Assert.Empty(user.Tokens);
        Received.InOrder(() =>
        {
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
            _grants.RevokeTokensAsync(user.Id, CancellationToken.None);
        });
        await _grants.DidNotReceiveWithAnyArgs().DeleteAllAsync(default, Cancellation);
    }

    [Fact]
    public async Task A_failed_revocation_after_a_reset_is_logged_as_an_error_and_the_reset_stands()
    {
        var user = WithToken(UserTokenPurpose.PasswordReset);
        _grants.RevokeTokensAsync(user.Id, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("store down"));

        var result = await Service().ResetPasswordAsync(new ResetPasswordRequest("sent-token", NewPassword, NewPassword), Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal("hash:" + NewPassword, user.PasswordHash);
        var entry = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains(user.Id.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Email, entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_rejected_password_keeps_the_link_usable()
    {
        var user = WithToken(UserTokenPurpose.PasswordReset);

        var result = await Service().ResetPasswordAsync(new ResetPasswordRequest("sent-token", "weak", "weak"), Cancellation);

        Assert.Contains(result.Errors, error => error.Field == nameof(ResetPasswordRequest.Password));
        Assert.Single(user.Tokens);
        Assert.Equal("hash", user.PasswordHash);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(Cancellation);
        await _grants.DidNotReceiveWithAnyArgs().RevokeTokensAsync(default, Cancellation);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("inactive")]
    [InlineData("confirmation token")]
    public async Task Resetting_fails_with_the_same_error_for_every_unusable_link(string reason)
    {
        var user = WithToken(reason == "confirmation token" ? UserTokenPurpose.EmailConfirmation : UserTokenPurpose.PasswordReset);

        if (reason == "expired")
        {
            _clock.Now += _options.PasswordResetTokenLifetime;
        }
        else if (reason == "inactive")
        {
            user.Deactivate();
        }

        var result = await Service().ResetPasswordAsync(new ResetPasswordRequest("sent-token", NewPassword, NewPassword), Cancellation);

        Assert.Equal([UserErrors.InvalidLink], result.Errors);
        Assert.Equal("hash", user.PasswordHash);
        await _grants.DidNotReceiveWithAnyArgs().RevokeTokensAsync(default, Cancellation);
    }

    [Fact]
    public async Task An_admin_sends_confirmations_without_the_cooldown()
    {
        var user = Stored();
        var service = Service();

        Assert.True((await service.SendConfirmationAsync(user.Id, Cancellation)).IsSuccess);
        Assert.True((await service.SendConfirmationAsync(user.Id, Cancellation)).IsSuccess);

        await _sender.Received(2).SendAsync(
            Arg.Is<AccountEmail>(email => email.Purpose == UserTokenPurpose.EmailConfirmation), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_admin_sends_password_resets_without_the_cooldown()
    {
        var user = Stored();
        var service = Service();

        Assert.True((await service.SendPasswordResetAsync(user.Id, Cancellation)).IsSuccess);
        Assert.True((await service.SendPasswordResetAsync(user.Id, Cancellation)).IsSuccess);

        await _sender.Received(2).SendAsync(
            Arg.Is<AccountEmail>(email => email.Purpose == UserTokenPurpose.PasswordReset), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(EmailProvider.Smtp)]
    [InlineData(EmailProvider.None)]
    public async Task Admin_sends_to_an_inactive_user_conflict_before_anything_else_and_issue_nothing(EmailProvider provider)
    {
        var user = Stored();
        user.ConfirmEmail();
        user.Deactivate();
        _options.Provider = provider;
        var service = Service();

        Assert.Equal([UserErrors.Inactive], (await service.SendConfirmationAsync(user.Id, Cancellation)).Errors);
        Assert.Equal([UserErrors.Inactive], (await service.SendPasswordResetAsync(user.Id, Cancellation)).Errors);
        Assert.Equal(ErrorKind.Conflict, UserErrors.Inactive.Kind);
        Assert.Empty(user.Tokens);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(Cancellation);
        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, Cancellation);
    }

    [Fact]
    public async Task Admin_sends_report_unknown_users_disabled_email_and_confirmed_addresses()
    {
        var user = Stored();
        user.ConfirmEmail();
        var service = Service();

        Assert.Equal([UserErrors.NotFound], (await service.SendConfirmationAsync(Guid.NewGuid(), Cancellation)).Errors);
        Assert.Equal([UserErrors.NotFound], (await service.SendPasswordResetAsync(Guid.NewGuid(), Cancellation)).Errors);
        Assert.Equal([UserErrors.EmailAlreadyConfirmed], (await service.SendConfirmationAsync(user.Id, Cancellation)).Errors);

        _options.Provider = EmailProvider.None;
        var disabled = Service();
        Assert.Equal([UserErrors.EmailDisabled], (await disabled.SendConfirmationAsync(user.Id, Cancellation)).Errors);
        Assert.Equal([UserErrors.EmailDisabled], (await disabled.SendPasswordResetAsync(user.Id, Cancellation)).Errors);
        Assert.Equal(ErrorKind.Conflict, UserErrors.EmailDisabled.Kind);
        Assert.Equal(ErrorKind.Conflict, UserErrors.EmailAlreadyConfirmed.Kind);
        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, Cancellation);
    }

    [Fact]
    public async Task An_email_is_written_in_the_current_ui_culture()
    {
        var user = Stored();
        var original = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr-TR");

        try
        {
            await Service().SendPasswordResetAsync(user.Id, Cancellation);
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }

        await _sender.Received(1).SendAsync(Arg.Is<AccountEmail>(email => email.Culture == "tr-TR"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void An_email_keeps_its_address_and_token_out_of_its_text_form()
    {
        var text = new AccountEmail(UserTokenPurpose.PasswordReset, Guid.NewGuid(), Email, "secret-token", "en").ToString();

        Assert.DoesNotContain(Email, text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token", text, StringComparison.Ordinal);
    }

    private User Stored(User? user = null)
    {
        user ??= User.Register(Email, "hash");
        _users.FindByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _users.FindByEmailAsync(Arg.Is<string>(email => email.Trim().Equals(Email, StringComparison.OrdinalIgnoreCase)), Arg.Any<CancellationToken>())
            .Returns(user);

        return user;
    }

    private User WithToken(UserTokenPurpose purpose)
    {
        var user = Stored();
        var hash = TestTokens.Hash("sent-token");
        user.IssueToken(purpose, hash, _clock.Now, purpose == UserTokenPurpose.PasswordReset
            ? _options.PasswordResetTokenLifetime
            : _options.ConfirmationTokenLifetime);
        _users.FindByTokenHashAsync(hash, Arg.Any<CancellationToken>()).Returns(user);

        return user;
    }

    private AccountEmailService Service() =>
        new(
            _users,
            _unitOfWork,
            TestTokens.Generator(),
            _sender,
            _hasher,
            _grants,
            _options,
            new ForgotPasswordRequestValidator(),
            new ResetPasswordRequestValidator(),
            _clock,
            _logger);
}
