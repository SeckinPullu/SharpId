using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Email;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Users;
using SharpId.Application.Options;
using SharpId.Domain;
using SharpId.Domain.Entities;

namespace SharpId.Application.UnitTests;

public sealed class UserServiceTests
{
    private const string Email = "ada@example.com";
    private const string Password = "Sharp-Id-2026";
    private const string StoredHash = "stored-hash";

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IPasswordHasher _hasher = Substitute.For<IPasswordHasher>();
    private readonly IEmailSender _sender = Substitute.For<IEmailSender>();
    private readonly RegistrationOptions _registration = new();
    private readonly EmailOptions _email = new();
    private readonly LockoutOptions _lockout = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly TestLogger<UserService> _logger = new();

    public UserServiceTests() => _hasher.Hash(Arg.Any<string>()).Returns(call => "hash:" + call.Arg<string>());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_saves_a_new_user_with_a_hashed_password()
    {
        var result = await CreateService().RegisterAsync(new RegisterUserRequest(Email, Password, Password), Cancellation);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.MustConfirmEmail);
        await _users.Received(1).AddAsync(
            Arg.Is<User>(user => user.Email == Email && user.PasswordHash == "hash:" + Password && user.Id == result.Value.Id
                && user.SecurityStamp == result.Value.SecurityStamp && user.Tokens.Count == 0),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, Cancellation);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Register_sends_a_confirmation_link_once_the_user_is_saved_while_email_is_on(bool required)
    {
        _email.Provider = EmailProvider.Smtp;
        _email.RequireConfirmation = required;
        User? added = null;
        await _users.AddAsync(Arg.Do<User>(user => added = user), Arg.Any<CancellationToken>());

        var result = await CreateService().RegisterAsync(new RegisterUserRequest(Email, Password, Password), Cancellation);

        Assert.Equal(required, result.Value.MustConfirmEmail);
        var token = Assert.Single(added!.Tokens);
        Assert.Equal(UserTokenPurpose.EmailConfirmation, token.Purpose);
        Assert.Equal(TestTokens.Hash("token-1"), token.TokenHash);
        Received.InOrder(() =>
        {
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
            _sender.SendAsync(new AccountEmail(UserTokenPurpose.EmailConfirmation, added.Id, Email, "token-1", CultureInfo.CurrentUICulture.Name), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Register_sends_nothing_when_the_email_is_taken_by_a_concurrent_request()
    {
        _email.Provider = EmailProvider.Smtp;
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new UniqueConstraintViolationException());

        await CreateService().RegisterAsync(new RegisterUserRequest(Email, Password, Password), Cancellation);

        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, Cancellation);
    }

    [Fact]
    public async Task Register_reports_a_taken_email_on_the_email_field()
    {
        _users.FindByEmailAsync(Email, Arg.Any<CancellationToken>()).Returns(User.Register(Email, StoredHash));

        var result = await CreateService().RegisterAsync(new RegisterUserRequest(Email, Password, Password), Cancellation);

        Assert.Equal([UserErrors.EmailTaken], result.Errors);
        Assert.Equal(nameof(RegisterUserRequest.Email), result.Errors[0].Field);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Register_reports_a_concurrent_duplicate_as_a_taken_email()
    {
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new UniqueConstraintViolationException());

        var result = await CreateService().RegisterAsync(new RegisterUserRequest(Email, Password, Password), Cancellation);

        Assert.Equal([UserErrors.EmailTaken], result.Errors);
    }

    [Fact]
    public async Task Register_returns_validation_errors_without_touching_storage()
    {
        var result = await CreateService().RegisterAsync(new RegisterUserRequest("nope", "weak", "other"), Cancellation);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Errors, error => error.Field == nameof(RegisterUserRequest.Email));
        Assert.Contains(result.Errors, error => error.Field == nameof(RegisterUserRequest.Password));
        Assert.Contains(result.Errors, error => error.Field == nameof(RegisterUserRequest.ConfirmPassword));
        await _users.DidNotReceiveWithAnyArgs().FindByEmailAsync(default!, Cancellation);
        _hasher.DidNotReceiveWithAnyArgs().Hash(default!);
    }

    [Fact]
    public async Task Register_is_refused_while_registration_is_disabled()
    {
        _registration.Enabled = false;

        var result = await CreateService().RegisterAsync(new RegisterUserRequest(Email, Password, Password), Cancellation);

        Assert.Equal([UserErrors.RegistrationDisabled], result.Errors);
        await _users.DidNotReceiveWithAnyArgs().AddAsync(default!, Cancellation);
    }

    [Fact]
    public async Task Email_is_available_when_well_formed_and_unused() =>
        Assert.True(await CreateService().IsEmailAvailableAsync(new EmailAvailabilityRequest(Email), Cancellation));

    [Fact]
    public async Task Email_is_unavailable_when_any_user_holds_it()
    {
        var inactive = User.Register(Email, StoredHash);
        inactive.Deactivate();
        _users.FindByEmailAsync(Email, Arg.Any<CancellationToken>()).Returns(inactive);

        Assert.False(await CreateService().IsEmailAvailableAsync(new EmailAvailabilityRequest(Email), Cancellation));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-email")]
    public async Task Malformed_email_is_unavailable_without_a_lookup(string? email)
    {
        Assert.False(await CreateService().IsEmailAvailableAsync(new EmailAvailabilityRequest(email), Cancellation));
        await _users.DidNotReceiveWithAnyArgs().FindByEmailAsync(default!, Cancellation);
    }

    [Fact]
    public async Task Email_is_unavailable_while_registration_is_disabled()
    {
        _registration.Enabled = false;

        Assert.False(await CreateService().IsEmailAvailableAsync(new EmailAvailabilityRequest(Email), Cancellation));
    }

    [Fact]
    public async Task Sign_in_succeeds_with_the_right_password()
    {
        var user = GivenUser(PasswordVerification.Success);

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal(user.Id, result.Value.Id);
        Assert.Equal(user.SecurityStamp, result.Value.SecurityStamp);
        Assert.False(result.Value.MustConfirmEmail);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sign_in_upgrades_an_outdated_hash_and_keeps_the_security_stamp()
    {
        var user = GivenUser(PasswordVerification.SuccessRehashNeeded);
        var stamp = user.SecurityStamp;

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal("hash:" + Password, user.PasswordHash);
        Assert.Equal(stamp, result.Value.SecurityStamp);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sign_in_of_an_unconfirmed_user_waits_for_confirmation_while_it_is_required()
    {
        _email.Provider = EmailProvider.Smtp;
        _email.RequireConfirmation = true;
        GivenUser(PasswordVerification.Success);

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.True(result.Value.MustConfirmEmail);
    }

    [Fact]
    public async Task Sign_in_of_an_unconfirmed_user_succeeds_while_confirmation_is_optional()
    {
        _email.Provider = EmailProvider.Smtp;
        GivenUser(PasswordVerification.Success);

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.False(result.Value.MustConfirmEmail);
    }

    [Fact]
    public async Task Sign_in_of_a_confirmed_user_succeeds_while_confirmation_is_required()
    {
        _email.Provider = EmailProvider.Smtp;
        _email.RequireConfirmation = true;
        GivenUser(PasswordVerification.Success).ConfirmEmail();

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.False(result.Value.MustConfirmEmail);
    }

    [Fact]
    public async Task Sign_in_of_a_user_with_mfa_waits_for_the_challenge_and_keeps_counted_failures()
    {
        var user = GivenUser(PasswordVerification.Success);
        user.EnableMfa("JBSWY3DPEHPK3PXP", [new string('a', UserRecoveryCode.CodeHashLength)], acceptedStep: 1);
        SetStored(user, nameof(User.AccessFailedCount), 2);
        SetStored<DateTimeOffset?>(user, nameof(User.LastFailedAt), _clock.Now);

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.True(result.Value.MustChallengeMfa);
        Assert.False(result.Value.MustConfirmEmail);
        Assert.Equal(2, user.AccessFailedCount);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        Assert.Contains(_logger.Entries, entry => entry.Message.Contains("MFA challenge", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Sign_in_of_a_user_without_mfa_needs_no_challenge()
    {
        GivenUser(PasswordVerification.Success);

        Assert.False((await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation)).Value.MustChallengeMfa);
    }

    [Fact]
    public async Task Email_confirmation_comes_before_the_mfa_challenge()
    {
        _email.Provider = EmailProvider.Smtp;
        _email.RequireConfirmation = true;
        GivenUser(PasswordVerification.Success).EnableMfa("JBSWY3DPEHPK3PXP", [new string('a', UserRecoveryCode.CodeHashLength)], acceptedStep: 1);

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.True(result.Value.MustConfirmEmail);
        Assert.False(result.Value.MustChallengeMfa);
    }

    [Fact]
    public async Task A_wrong_password_never_reveals_that_confirmation_is_missing()
    {
        _email.Provider = EmailProvider.Smtp;
        _email.RequireConfirmation = true;
        GivenUser(PasswordVerification.Failed);

        var result = await CreateService().SignInAsync(new SignInRequest(Email, "Wrong-Pass-1"), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
    }

    [Fact]
    public async Task Sign_in_with_an_unknown_email_spends_a_verification_and_fails_generically()
    {
        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
        _hasher.Received(1).SimulateVerification(Password);
    }

    [Fact]
    public async Task Sign_in_with_a_wrong_password_fails_generically()
    {
        GivenUser(PasswordVerification.Failed);

        var result = await CreateService().SignInAsync(new SignInRequest(Email, "Wrong-Pass-1"), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
    }

    [Theory]
    [InlineData(PasswordVerification.Success)]
    [InlineData(PasswordVerification.SuccessRehashNeeded)]
    public async Task Sign_in_of_an_inactive_user_fails_generically_without_a_rehash(PasswordVerification verification)
    {
        var user = GivenUser(verification);
        user.Deactivate();

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
        _hasher.Received(1).Verify(StoredHash, Password);
        Assert.Equal(StoredHash, user.PasswordHash);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sign_in_does_not_apply_the_password_policy()
    {
        GivenUser(PasswordVerification.Success);

        Assert.True((await CreateService().SignInAsync(new SignInRequest(Email, "short"), Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task Sign_in_rejects_an_overlong_password_before_hashing()
    {
        GivenUser(PasswordVerification.Success);

        var result = await CreateService().SignInAsync(
            new SignInRequest(Email, new string('x', PasswordPolicy.MaxLength + 1)), Cancellation);

        Assert.False(result.IsSuccess);
        _hasher.DidNotReceiveWithAnyArgs().Verify(default!, default!);
        _hasher.DidNotReceiveWithAnyArgs().SimulateVerification(default!);
    }

    [Fact]
    public async Task Sign_in_for_a_user_without_a_password_fails_like_an_unknown_email()
    {
        _users.FindByEmailAsync(Email, Arg.Any<CancellationToken>()).Returns(User.Create(Email, passwordHash: null));

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
        _hasher.Received(1).SimulateVerification(Password);
        _hasher.DidNotReceiveWithAnyArgs().Verify(default!, default!);
    }

    [Fact]
    public async Task A_wrong_password_is_counted_and_saved()
    {
        var user = GivenUser(PasswordVerification.Failed);

        await CreateService().SignInAsync(new SignInRequest(Email, "Wrong-Pass-1"), Cancellation);

        Assert.Equal(1, user.AccessFailedCount);
        Assert.Equal(_clock.Now, user.LastFailedAt);
        Assert.Null(user.LockoutEnd);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_last_allowed_wrong_password_locks_the_user_and_logs_the_user_id_only()
    {
        var user = GivenUser(PasswordVerification.Failed);
        var service = CreateService();

        for (var attempt = 0; attempt < _lockout.MaxFailedAttempts; attempt++)
        {
            Assert.Equal([UserErrors.InvalidCredentials], (await service.SignInAsync(new SignInRequest(Email, "Wrong-Pass-1"), Cancellation)).Errors);
        }

        Assert.Equal(_clock.Now + _lockout.Duration, user.LockoutEnd);
        var locked = Assert.Single(_logger.Entries, entry => entry.Message.Contains("locked out", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, locked.Level);
        Assert.Equal($"User {user.Id} locked out", locked.Message);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Message.Contains(Email, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task During_a_lockout_even_the_right_password_fails_without_being_checked()
    {
        var user = GivenLockedOutUser(PasswordVerification.Success);
        _hasher.ClearReceivedCalls();
        _unitOfWork.ClearReceivedCalls();

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
        _hasher.Received(1).SimulateVerification(Password);
        _hasher.DidNotReceiveWithAnyArgs().Verify(default!, default!);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        Assert.Equal(_lockout.MaxFailedAttempts, user.AccessFailedCount);
        Assert.Contains(_logger.Entries, entry => entry.Message == $"Sign-in attempt for user {user.Id} during a lockout");
    }

    [Fact]
    public async Task Once_the_lockout_ends_the_right_password_signs_in_and_clears_the_count()
    {
        var user = GivenLockedOutUser(PasswordVerification.Success);
        _unitOfWork.ClearReceivedCalls();
        _clock.Now = user.LockoutEnd!.Value;

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, user.AccessFailedCount);
        Assert.Null(user.LockoutEnd);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Once_the_lockout_ends_a_wrong_password_starts_a_fresh_count()
    {
        var user = GivenLockedOutUser(PasswordVerification.Failed);
        _clock.Now = user.LockoutEnd!.Value;

        await CreateService().SignInAsync(new SignInRequest(Email, "Wrong-Pass-1"), Cancellation);

        Assert.Equal(1, user.AccessFailedCount);
        Assert.Null(user.LockoutEnd);
    }

    [Fact]
    public async Task A_successful_sign_in_clears_earlier_failures()
    {
        var user = GivenUser(PasswordVerification.Failed);
        var service = CreateService();
        await service.SignInAsync(new SignInRequest(Email, "Wrong-Pass-1"), Cancellation);
        _hasher.Verify(StoredHash, Password).Returns(PasswordVerification.Success);

        Assert.True((await service.SignInAsync(new SignInRequest(Email, Password), Cancellation)).IsSuccess);

        Assert.Equal(0, user.AccessFailedCount);
        Assert.Null(user.LastFailedAt);
        await _unitOfWork.Received(2).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_wrong_password_for_an_inactive_user_is_not_counted()
    {
        var user = GivenUser(PasswordVerification.Failed);
        user.Deactivate();

        await CreateService().SignInAsync(new SignInRequest(Email, "Wrong-Pass-1"), Cancellation);

        Assert.Equal(0, user.AccessFailedCount);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Unknown_emails_and_users_without_a_password_save_nothing()
    {
        var passwordless = User.Create("nopass@example.com", passwordHash: null);
        _users.FindByEmailAsync("nopass@example.com", Arg.Any<CancellationToken>()).Returns(passwordless);
        var service = CreateService();

        await service.SignInAsync(new SignInRequest(Email, Password), Cancellation);
        await service.SignInAsync(new SignInRequest("nopass@example.com", Password), Cancellation);

        Assert.Equal(0, passwordless.AccessFailedCount);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_failure_that_loses_a_race_is_counted_again_on_the_user_read_afresh()
    {
        var user = GivenUser(PasswordVerification.Failed);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(_ => throw new ConcurrencyConflictException(), _ => Task.FromResult(1));

        // The concurrent request saved a failure of its own.
        _users.ReloadAsync(user, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            SetStored(user, nameof(User.AccessFailedCount), 1);
            SetStored<DateTimeOffset?>(user, nameof(User.LastFailedAt), _clock.Now);

            return true;
        });

        var result = await CreateService().SignInAsync(new SignInRequest(Email, "Wrong-Pass-1"), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
        Assert.Equal(2, user.AccessFailedCount);
        await _users.Received(1).ReloadAsync(user, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(2).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_failure_read_afresh_after_a_concurrent_lockout_is_not_counted()
    {
        var user = GivenUser(PasswordVerification.Failed);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(_ => throw new ConcurrencyConflictException(), _ => Task.FromResult(1));
        _users.ReloadAsync(user, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            SetStored(user, nameof(User.AccessFailedCount), _lockout.MaxFailedAttempts);
            SetStored<DateTimeOffset?>(user, nameof(User.LockoutEnd), _clock.Now.AddMinutes(10));

            return true;
        });

        await CreateService().SignInAsync(new SignInRequest(Email, "Wrong-Pass-1"), Cancellation);

        Assert.Equal(_lockout.MaxFailedAttempts, user.AccessFailedCount);
        Assert.Equal(_clock.Now.AddMinutes(10), user.LockoutEnd);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_failure_is_retried_once_per_allowed_attempt_and_then_fails_generically_with_a_warning()
    {
        var user = GivenUser(PasswordVerification.Failed);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());

        // The stored user never changes, as if every write that beat this one were undone again.
        _users.ReloadAsync(user, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            SetStored(user, nameof(User.AccessFailedCount), 0);
            SetStored<DateTimeOffset?>(user, nameof(User.LastFailedAt), null);

            return true;
        });

        var result = await CreateService().SignInAsync(new SignInRequest(Email, "Wrong-Pass-1"), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
        await _unitOfWork.Received(_lockout.MaxFailedAttempts + 1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _users.Received(_lockout.MaxFailedAttempts).ReloadAsync(user, Arg.Any<CancellationToken>());
        AssertGaveUpWithWarning(user);
    }

    [Fact]
    public async Task A_successful_sign_in_write_gives_up_after_three_retries_and_fails_generically_with_a_warning()
    {
        var user = GivenUser(PasswordVerification.SuccessRehashNeeded);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());
        _users.ReloadAsync(user, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            SetStored(user, nameof(User.PasswordHash), StoredHash);

            return true;
        });

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
        await _unitOfWork.Received(4).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _users.Received(3).ReloadAsync(user, Arg.Any<CancellationToken>());
        AssertGaveUpWithWarning(user);
    }

    [Fact]
    public async Task A_failure_read_afresh_after_a_concurrent_deactivation_is_not_counted()
    {
        var user = GivenUser(PasswordVerification.Failed);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(_ => throw new ConcurrencyConflictException(), _ => Task.FromResult(1));
        _users.ReloadAsync(user, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            SetStored(user, nameof(User.AccessFailedCount), 0);
            SetStored<DateTimeOffset?>(user, nameof(User.LastFailedAt), null);
            user.Deactivate();

            return true;
        });

        var result = await CreateService().SignInAsync(new SignInRequest(Email, "Wrong-Pass-1"), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
        Assert.Equal(0, user.AccessFailedCount);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_right_password_loses_to_a_concurrent_deactivation()
    {
        var user = GivenUser(PasswordVerification.SuccessRehashNeeded);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(_ => throw new ConcurrencyConflictException(), _ => Task.FromResult(1));
        _users.ReloadAsync(user, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            SetStored(user, nameof(User.PasswordHash), StoredHash);
            user.Deactivate();

            return true;
        });

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_right_password_loses_to_a_lockout_started_concurrently()
    {
        var user = GivenUser(PasswordVerification.SuccessRehashNeeded);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(_ => throw new ConcurrencyConflictException(), _ => Task.FromResult(1));
        _users.ReloadAsync(user, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            SetStored(user, nameof(User.PasswordHash), StoredHash);
            SetStored(user, nameof(User.AccessFailedCount), _lockout.MaxFailedAttempts);
            SetStored<DateTimeOffset?>(user, nameof(User.LockoutEnd), _clock.Now.AddMinutes(10));

            return true;
        });

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
        Assert.Equal(_clock.Now.AddMinutes(10), user.LockoutEnd);
        Assert.Equal(StoredHash, user.PasswordHash);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_right_password_loses_to_a_password_set_concurrently()
    {
        var user = GivenUser(PasswordVerification.Failed);
        var service = CreateService();
        await service.SignInAsync(new SignInRequest(Email, "Wrong-Pass-1"), Cancellation);
        _hasher.Verify(StoredHash, Password).Returns(PasswordVerification.Success);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(_ => throw new ConcurrencyConflictException(), _ => Task.FromResult(1));
        _users.ReloadAsync(user, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            user.SetPassword("hash:Sharp-Id-2027");

            return true;
        });

        var result = await service.SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
    }

    [Fact]
    public async Task A_right_password_for_a_user_deleted_concurrently_fails()
    {
        var user = GivenUser(PasswordVerification.SuccessRehashNeeded);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());
        _users.ReloadAsync(user, Arg.Any<CancellationToken>()).Returns(false);

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.Equal([UserErrors.InvalidCredentials], result.Errors);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_hash_upgraded_by_a_concurrent_sign_in_is_kept()
    {
        var user = GivenUser(PasswordVerification.SuccessRehashNeeded);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(_ => throw new ConcurrencyConflictException(), _ => Task.FromResult(1));
        _users.ReloadAsync(user, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            user.UpgradePasswordHash("hash:upgraded-elsewhere");

            return true;
        });

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal("hash:upgraded-elsewhere", user.PasswordHash);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private void AssertGaveUpWithWarning(User user)
    {
        var warning = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(user.Id.ToString(), warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Email, warning.Message, StringComparison.OrdinalIgnoreCase);
    }

    private User GivenLockedOutUser(PasswordVerification verification)
    {
        var user = GivenUser(verification);

        for (var attempt = 0; attempt < _lockout.MaxFailedAttempts; attempt++)
        {
            user.RecordFailedSignIn(_clock.Now, new LockoutPolicy(_lockout.MaxFailedAttempts, _lockout.FailureWindow, _lockout.Duration));
        }

        return user;
    }

    private User GivenUser(PasswordVerification verification)
    {
        var user = User.Register(Email, StoredHash);
        _users.FindByEmailAsync(Email, Arg.Any<CancellationToken>()).Returns(user);
        _hasher.Verify(StoredHash, Arg.Any<string>()).Returns(verification);

        return user;
    }

    private UserService CreateService() =>
        new(
            _users,
            _unitOfWork,
            _hasher,
            new AccountEmailService(
                _users,
                _unitOfWork,
                TestTokens.Generator(),
                _sender,
                _hasher,
                Substitute.For<IUserGrantStore>(),
                _email,
                new ForgotPasswordRequestValidator(),
                new ResetPasswordRequestValidator(),
                TimeProvider.System,
                NullLogger<AccountEmailService>.Instance),
            _registration,
            _lockout,
            new EmailAvailabilityRequestValidator(),
            new RegisterUserRequestValidator(),
            new SignInRequestValidator(),
            _clock,
            _logger);

    private static void SetStored<T>(User user, string property, T value) =>
        typeof(User).GetProperty(property)!.SetValue(user, value);
}
