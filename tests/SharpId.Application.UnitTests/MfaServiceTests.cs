using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Authorization;
using SharpId.Application.Common;
using SharpId.Application.Options;
using SharpId.Application.Users;
using SharpId.Domain.Entities;

namespace SharpId.Application.UnitTests;

public sealed class MfaServiceTests
{
    private const string Email = "ada@example.com";
    private const string Password = "Sharp-Id-2026";
    private const string StoredHash = "stored-hash";
    private const string Secret = "JBSWY3DPEHPK3PXP";
    private const string TotpCode = "123456";
    private const long Step = 10;

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IPasswordHasher _hasher = Substitute.For<IPasswordHasher>();
    private readonly ITotpService _totp = Substitute.For<ITotpService>();
    private readonly IQrCodeRenderer _qr = Substitute.For<IQrCodeRenderer>();
    private readonly BrandingOptions _branding = new() { Name = "Sharp Co" };
    private readonly LockoutOptions _lockout = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly TestLogger<MfaService> _logger = new();
    private readonly GeneratedRecoveryCodes _codes = RecoveryCodes.Generate();
    private readonly User _user;

    public MfaServiceTests()
    {
        _user = User.Register(Email, StoredHash);
        _users.FindWithRecoveryCodesAsync(_user.Id, Arg.Any<CancellationToken>()).Returns(_user);
        _hasher.Verify(StoredHash, Password).Returns(PasswordVerification.Success);
        _totp.Verify(Arg.Any<string>(), TotpCode, Arg.Any<DateTimeOffset>(), Arg.Any<long?>()).Returns(Step);
        _totp.GenerateSecret().Returns(Secret);
        _totp.CreateUri(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns("otpauth://uri");
        _qr.RenderSvg("otpauth://uri").Returns("<svg/>");
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private UserSession Session => new(_user.Id, _clock.Now, _user.SecurityStamp);

    [Fact]
    public async Task The_status_tells_whether_mfa_is_on_and_how_many_codes_are_left()
    {
        Assert.Equal(new MfaStatus(false, 0), (await CreateService().GetStatusAsync(Session, Cancellation)).Value);

        EnableMfa();

        var status = (await CreateService().GetStatusAsync(Session, Cancellation)).Value;

        Assert.Equal(new MfaStatus(true, 10), status);
        Assert.False(status.RecoveryCodesLow);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(0, true)]
    public void Few_recovery_codes_are_a_warning_only_while_mfa_is_on(int left, bool low) =>
        Assert.Equal(low, new MfaStatus(true, left).RecoveryCodesLow);

    [Fact]
    public void Recovery_codes_are_no_warning_while_mfa_is_off() =>
        Assert.False(new MfaStatus(false, 0).RecoveryCodesLow);

    [Fact]
    public async Task A_session_with_an_old_stamp_or_for_an_inactive_or_unknown_user_must_sign_in_again()
    {
        var stale = Session with { SecurityStamp = "old" };
        var unknown = new UserSession(Guid.NewGuid(), _clock.Now, "stamp");
        var service = CreateService();

        Assert.Equal([MfaErrors.SignInAgain], (await service.GetStatusAsync(stale, Cancellation)).Errors);
        Assert.Equal([MfaErrors.SignInAgain], (await service.GetStatusAsync(unknown, Cancellation)).Errors);

        _user.Deactivate();

        Assert.Equal([MfaErrors.SignInAgain], (await service.GetStatusAsync(Session, Cancellation)).Errors);
    }

    [Fact]
    public async Task Enrollment_describes_a_new_secret_with_the_product_name_and_the_email_in_the_uri()
    {
        var enrollment = (await CreateService().BeginEnrollmentAsync(Session, secret: null, Cancellation)).Value;

        Assert.Equal(Secret, enrollment.Secret);
        Assert.Equal("JBSW Y3DP EHPK 3PXP", enrollment.DisplaySecret);
        Assert.Equal("<svg/>", enrollment.QrSvg);
        _totp.Received(1).CreateUri("Sharp Co", Email, Secret);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        Assert.False(_user.MfaEnabled);
    }

    [Fact]
    public async Task Enrollment_describes_the_secret_the_caller_carries_instead_of_making_another()
    {
        var enrollment = (await CreateService().BeginEnrollmentAsync(Session, "ABCDEFGHIJ", Cancellation)).Value;

        Assert.Equal("ABCDEFGHIJ", enrollment.Secret);
        Assert.Equal("ABCD EFGH IJ", enrollment.DisplaySecret);
        _totp.DidNotReceive().GenerateSecret();
    }

    [Fact]
    public async Task Enrollment_is_refused_while_mfa_is_on()
    {
        EnableMfa();

        Assert.Equal([MfaErrors.AlreadyEnabled], (await CreateService().BeginEnrollmentAsync(Session, null, Cancellation)).Errors);
    }

    [Fact]
    public async Task A_valid_code_turns_mfa_on_stores_the_secret_and_shows_ten_recovery_codes_once()
    {
        var stamp = _user.SecurityStamp;

        var result = await CreateService().EnableAsync(Session, Secret, " 123 456 ", Cancellation);

        Assert.True(result.IsSuccess);
        Assert.True(_user.MfaEnabled);
        Assert.Equal(Secret, _user.TotpSecret);
        Assert.Equal(Step, _user.LastTotpStep);
        Assert.NotEqual(stamp, _user.SecurityStamp);
        Assert.Equal(_user.SecurityStamp, result.Value.SecurityStamp);
        Assert.Equal(10, result.Value.RecoveryCodes.Count);
        Assert.Equal(
            result.Value.RecoveryCodes.Select(code => RecoveryCodes.Hash(RecoveryCodes.Normalize(code)!)).Order(),
            _user.RecoveryCodes.Select(code => code.CodeHash).Order());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("000000")]
    [InlineData("12345")]
    [InlineData("abcdef")]
    [InlineData("")]
    [InlineData(null)]
    public async Task A_wrong_code_stores_nothing_and_counts_for_nothing(string? code)
    {
        var result = await CreateService().EnableAsync(Session, Secret, code, Cancellation);

        Assert.Equal([MfaErrors.InvalidCode], result.Errors);
        Assert.False(_user.MfaEnabled);
        Assert.Equal(0, _user.AccessFailedCount);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Enabling_while_mfa_is_on_changes_nothing()
    {
        EnableMfa();

        var result = await CreateService().EnableAsync(Session, "OTHER", TotpCode, Cancellation);

        Assert.Equal([MfaErrors.AlreadyEnabled], result.Errors);
        Assert.Equal(Secret, _user.TotpSecret);
    }

    [Fact]
    public async Task Enabling_with_a_session_that_has_ended_is_refused()
    {
        var result = await CreateService().EnableAsync(Session with { SecurityStamp = "old" }, Secret, TotpCode, Cancellation);

        Assert.Equal([MfaErrors.SignInAgain], result.Errors);
        Assert.False(_user.MfaEnabled);
    }

    [Fact]
    public async Task Enabling_that_loses_a_race_is_saved_once_and_answers_conflict()
    {
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());

        var result = await CreateService().EnableAsync(Session, Secret, TotpCode, Cancellation);

        Assert.Equal([MfaErrors.Conflict], result.Errors);
        Assert.Equal("The account changed while saving. Try again.", MfaErrors.Conflict.Message);
        _unitOfWork.Received(1).DiscardChanges();
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _users.DidNotReceiveWithAnyArgs().ReloadAsync(default!, Cancellation);
    }

    [Fact]
    public async Task Turning_mfa_on_logs_the_user_id_and_neither_secret_nor_codes()
    {
        var result = await CreateService().EnableAsync(Session, Secret, TotpCode, Cancellation);

        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Contains(_user.Id.ToString(), entry.Message, StringComparison.Ordinal);
        AssertLogsHold(result.Value.RecoveryCodes.Append(Secret).Append(Email).Append(TotpCode));
    }

    [Fact]
    public async Task Disabling_with_an_authenticator_code_turns_mfa_off_and_renews_the_stamp()
    {
        EnableMfa();
        var stamp = _user.SecurityStamp;

        var result = await CreateService().DisableAsync(Session, Password, TotpCode, Cancellation);

        Assert.True(result.IsSuccess);
        Assert.False(_user.MfaEnabled);
        Assert.Empty(_user.RecoveryCodes);
        Assert.NotEqual(stamp, _user.SecurityStamp);
        Assert.Equal(_user.SecurityStamp, result.Value.SecurityStamp);
    }

    [Fact]
    public async Task Disabling_with_a_recovery_code_consumes_it_and_turns_mfa_off()
    {
        EnableMfa();

        var result = await CreateService().DisableAsync(Session, Password, _codes.Codes[0], Cancellation);

        Assert.True(result.IsSuccess);
        Assert.False(_user.MfaEnabled);
        Assert.Empty(_user.RecoveryCodes);
        _totp.DidNotReceiveWithAnyArgs().Verify(default!, default!, default, default);
    }

    [Fact]
    public async Task Disabling_with_a_wrong_password_is_counted_and_asks_for_no_code()
    {
        EnableMfa();
        _hasher.Verify(StoredHash, "wrong").Returns(PasswordVerification.Failed);

        var result = await CreateService().DisableAsync(Session, "wrong", TotpCode, Cancellation);

        Assert.Equal([MfaErrors.InvalidPassword], result.Errors);
        Assert.Equal(1, _user.AccessFailedCount);
        Assert.True(_user.MfaEnabled);
        _totp.DidNotReceiveWithAnyArgs().Verify(default!, default!, default, default);
    }

    [Fact]
    public async Task Disabling_with_a_wrong_code_is_counted()
    {
        EnableMfa();

        var result = await CreateService().DisableAsync(Session, Password, "000000", Cancellation);

        Assert.Equal([MfaErrors.InvalidCode], result.Errors);
        Assert.Equal(1, _user.AccessFailedCount);
        Assert.True(_user.MfaEnabled);
        Assert.Equal(10, _user.RecoveryCodes.Count);
    }

    [Fact]
    public async Task Disabling_with_a_wrong_recovery_code_is_counted()
    {
        EnableMfa();

        var result = await CreateService().DisableAsync(Session, Password, "aaaa-bbbb-cccc-dddd", Cancellation);

        Assert.Equal([MfaErrors.InvalidCode], result.Errors);
        Assert.Equal(1, _user.AccessFailedCount);
    }

    [Fact]
    public async Task Enough_wrong_codes_on_the_security_form_lock_the_user_like_wrong_passwords()
    {
        EnableMfa();
        var service = CreateService();

        for (var attempt = 0; attempt < _lockout.MaxFailedAttempts; attempt++)
        {
            await service.DisableAsync(Session, Password, "000000", Cancellation);
        }

        Assert.Equal(_clock.Now + _lockout.Duration, _user.LockoutEnd);
    }

    [Fact]
    public async Task During_a_lockout_the_security_forms_say_so_and_check_nothing()
    {
        EnableMfa();
        SetStored<DateTimeOffset?>(_user, nameof(User.LockoutEnd), _clock.Now.AddMinutes(5));

        var disable = await CreateService().DisableAsync(Session, Password, TotpCode, Cancellation);
        var regenerate = await CreateService().RegenerateRecoveryCodesAsync(Session, Password, TotpCode, Cancellation);

        Assert.Equal([MfaErrors.TooManyAttempts], disable.Errors);
        Assert.Equal([MfaErrors.TooManyAttempts], regenerate.Errors);
        Assert.Equal("Too many attempts. Try again later.", MfaErrors.TooManyAttempts.Message);
        Assert.True(_user.MfaEnabled);
        _hasher.DidNotReceiveWithAnyArgs().Verify(default!, default!);
        _totp.DidNotReceiveWithAnyArgs().Verify(default!, default!, default, default);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_forged_form_for_a_user_without_mfa_is_refused_without_a_check()
    {
        var result = await CreateService().DisableAsync(Session, Password, TotpCode, Cancellation);

        Assert.Equal([MfaErrors.NotEnabled], result.Errors);
        _hasher.DidNotReceiveWithAnyArgs().Verify(default!, default!);
    }

    [Theory]
    [InlineData(true, "123456")]
    [InlineData(false, "recovery")]
    public async Task A_conflict_on_disabling_is_saved_once_spends_nothing_and_counts_for_nothing(bool authenticator, string kind)
    {
        EnableMfa();
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());
        var code = authenticator ? kind : _codes.Codes[0];

        var result = await CreateService().DisableAsync(Session, Password, code, Cancellation);

        Assert.Equal([MfaErrors.Conflict], result.Errors);
        Assert.Equal(0, _user.AccessFailedCount);
        _unitOfWork.Received(1).DiscardChanges();

        // One save carries the code and the change together, so no earlier save can have spent the code.
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _users.DidNotReceiveWithAnyArgs().ReloadAsync(default!, Cancellation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_conflict_on_new_recovery_codes_is_saved_once_and_answers_conflict(bool authenticator)
    {
        EnableMfa();
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());

        var result = await CreateService().RegenerateRecoveryCodesAsync(Session, Password, authenticator ? TotpCode : _codes.Codes[0], Cancellation);

        Assert.Equal([MfaErrors.Conflict], result.Errors);
        Assert.Equal(0, _user.AccessFailedCount);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _users.DidNotReceiveWithAnyArgs().ReloadAsync(default!, Cancellation);
    }

    [Fact]
    public async Task Disabling_with_a_code_and_the_change_goes_through_one_save()
    {
        EnableMfa();

        await CreateService().DisableAsync(Session, Password, TotpCode, Cancellation);

        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_successful_security_change_forgets_counted_failures()
    {
        EnableMfa();
        SetStored(_user, nameof(User.AccessFailedCount), 2);
        SetStored<DateTimeOffset?>(_user, nameof(User.LastFailedAt), _clock.Now);

        await CreateService().DisableAsync(Session, Password, TotpCode, Cancellation);

        Assert.Equal(0, _user.AccessFailedCount);
    }

    [Fact]
    public async Task New_recovery_codes_replace_all_and_leave_the_stamp_and_mfa_alone()
    {
        EnableMfa();
        var stamp = _user.SecurityStamp;

        var result = await CreateService().RegenerateRecoveryCodesAsync(Session, Password, TotpCode, Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal(10, result.Value.Codes.Count);
        Assert.Equal(
            result.Value.Codes.Select(code => RecoveryCodes.Hash(RecoveryCodes.Normalize(code)!)).Order(),
            _user.RecoveryCodes.Select(code => code.CodeHash).Order());
        Assert.Empty(_user.RecoveryCodes.Select(code => code.CodeHash).Intersect(_codes.Hashes));
        Assert.Equal(stamp, _user.SecurityStamp);
        Assert.True(_user.MfaEnabled);
    }

    [Fact]
    public async Task New_recovery_codes_may_be_asked_for_with_a_recovery_code_which_is_spent()
    {
        EnableMfa();

        var result = await CreateService().RegenerateRecoveryCodesAsync(Session, Password, _codes.Codes[3], Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal(10, _user.RecoveryCodes.Count);
        Assert.DoesNotContain(_user.RecoveryCodes, code => code.CodeHash == _codes.Hashes[3]);
    }

    [Fact]
    public async Task New_recovery_codes_need_the_right_password_and_code()
    {
        EnableMfa();
        _hasher.Verify(StoredHash, "wrong").Returns(PasswordVerification.Failed);

        Assert.Equal([MfaErrors.InvalidPassword], (await CreateService().RegenerateRecoveryCodesAsync(Session, "wrong", TotpCode, Cancellation)).Errors);
        Assert.Equal([MfaErrors.InvalidCode], (await CreateService().RegenerateRecoveryCodesAsync(Session, Password, "000000", Cancellation)).Errors);
        Assert.Equal(2, _user.AccessFailedCount);
        Assert.Equal(_codes.Hashes.Order(), _user.RecoveryCodes.Select(code => code.CodeHash).Order());
    }

    [Fact]
    public async Task The_challenge_passes_with_an_authenticator_code_and_records_the_step()
    {
        EnableMfa();
        SetStored(_user, nameof(User.AccessFailedCount), 2);
        SetStored<DateTimeOffset?>(_user, nameof(User.LastFailedAt), _clock.Now);

        var result = await CreateService().VerifyChallengeAsync(_user.Id, _user.SecurityStamp, TotpCode, Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal(_user.Id, result.Value.UserId);
        Assert.Equal(_user.SecurityStamp, result.Value.SecurityStamp);
        Assert.Equal(["pwd", "otp", "mfa"], result.Value.Methods);
        Assert.Equal(Step, _user.LastTotpStep);
        Assert.Equal(0, _user.AccessFailedCount);
    }

    [Fact]
    public async Task The_challenge_passes_with_a_recovery_code_which_is_spent_once()
    {
        EnableMfa();
        var service = CreateService();

        var first = await service.VerifyChallengeAsync(_user.Id, _user.SecurityStamp, _codes.Codes[0].ToUpperInvariant(), Cancellation);
        var second = await service.VerifyChallengeAsync(_user.Id, _user.SecurityStamp, _codes.Codes[0], Cancellation);

        Assert.Equal(["pwd", "mfa"], first.Value.Methods);
        Assert.Equal([MfaErrors.InvalidCode], second.Errors);
        Assert.Equal(9, _user.RecoveryCodes.Count);
        _totp.DidNotReceiveWithAnyArgs().Verify(default!, default!, default, default);
    }

    [Fact]
    public async Task Using_a_recovery_code_logs_how_many_are_left_and_never_the_code()
    {
        EnableMfa();

        await CreateService().VerifyChallengeAsync(_user.Id, _user.SecurityStamp, _codes.Codes[0], Cancellation);

        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Contains(_user.Id.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.Contains("9 left", entry.Message, StringComparison.Ordinal);
        AssertLogsHold(_codes.Codes.Append(Email).Append(Secret));
    }

    [Theory]
    [InlineData("000000")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("not-a-code")]
    [InlineData("")]
    [InlineData(null)]
    public async Task A_wrong_challenge_entry_is_invalid_and_counts_toward_a_lockout(string? input)
    {
        EnableMfa();

        var result = await CreateService().VerifyChallengeAsync(_user.Id, _user.SecurityStamp, input, Cancellation);

        Assert.Equal([MfaErrors.InvalidCode], result.Errors);
        Assert.Equal("Invalid code.", MfaErrors.InvalidCode.Message);
        Assert.Equal(1, _user.AccessFailedCount);
    }

    [Fact]
    public async Task Exactly_six_digits_are_tried_as_an_authenticator_code_and_anything_else_as_a_recovery_code()
    {
        EnableMfa();
        var service = CreateService();

        await service.VerifyChallengeAsync(_user.Id, _user.SecurityStamp, "000000", Cancellation);
        _totp.Received(1).Verify(Secret, "000000", Arg.Any<DateTimeOffset>(), Arg.Any<long?>());
        _totp.ClearReceivedCalls();

        await service.VerifyChallengeAsync(_user.Id, _user.SecurityStamp, "0000000", Cancellation);
        await service.VerifyChallengeAsync(_user.Id, _user.SecurityStamp, "abcd-efgh-2345-6723", Cancellation);

        _totp.DidNotReceiveWithAnyArgs().Verify(default!, default!, default, default);
    }

    [Fact]
    public async Task Wrong_challenge_entries_lock_the_user_and_the_next_one_is_told_so_without_a_check()
    {
        EnableMfa();
        var service = CreateService();

        for (var attempt = 0; attempt < _lockout.MaxFailedAttempts; attempt++)
        {
            await service.VerifyChallengeAsync(_user.Id, _user.SecurityStamp, "000000", Cancellation);
        }

        _totp.ClearReceivedCalls();
        var result = await service.VerifyChallengeAsync(_user.Id, _user.SecurityStamp, TotpCode, Cancellation);

        Assert.Equal([MfaErrors.TooManyAttempts], result.Errors);
        Assert.Equal(_clock.Now + _lockout.Duration, _user.LockoutEnd);
        _totp.DidNotReceiveWithAnyArgs().Verify(default!, default!, default, default);
    }

    [Fact]
    public async Task A_replayed_authenticator_code_is_wrong()
    {
        EnableMfa();
        _totp.Verify(Secret, TotpCode, Arg.Any<DateTimeOffset>(), Step).Returns((long?)null);
        var service = CreateService();

        Assert.True((await service.VerifyChallengeAsync(_user.Id, _user.SecurityStamp, TotpCode, Cancellation)).IsSuccess);

        var replay = await service.VerifyChallengeAsync(_user.Id, _user.SecurityStamp, TotpCode, Cancellation);

        Assert.Equal([MfaErrors.InvalidCode], replay.Errors);
        Assert.Equal(1, _user.AccessFailedCount);
    }

    [Fact]
    public async Task A_parallel_second_use_of_a_challenge_code_loses_without_counting()
    {
        EnableMfa();
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());
        _users.ReloadAsync(_user, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            SetStored<long?>(_user, nameof(User.LastTotpStep), Step);

            return true;
        });

        var result = await CreateService().VerifyChallengeAsync(_user.Id, _user.SecurityStamp, TotpCode, Cancellation);

        Assert.Equal([MfaErrors.InvalidCode], result.Errors);
        Assert.Equal(0, _user.AccessFailedCount);
    }

    [Fact]
    public async Task A_parallel_second_use_of_a_challenge_recovery_code_loses_without_counting()
    {
        EnableMfa();
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());

        var result = await CreateService().VerifyChallengeAsync(_user.Id, _user.SecurityStamp, _codes.Codes[0], Cancellation);

        Assert.Equal([MfaErrors.InvalidCode], result.Errors);
        Assert.Equal(0, _user.AccessFailedCount);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_challenge_whose_stamp_is_renewed_before_the_reread_never_starts_a_session()
    {
        EnableMfa();
        var challengeStamp = _user.SecurityStamp;
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(_ => throw new ConcurrencyConflictException(), _ => Task.FromResult(1));

        // A password reset saved a new stamp, and the code was not spent by it.
        _users.ReloadAsync(_user, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            SetStored<long?>(_user, nameof(User.LastTotpStep), Step - 1);
            SetStored(_user, nameof(User.SecurityStamp), "renewed-by-a-reset");

            return true;
        });

        var result = await CreateService().VerifyChallengeAsync(_user.Id, challengeStamp, TotpCode, Cancellation);

        Assert.Equal([MfaErrors.SignInAgain], result.Errors);
        Assert.Equal(0, _user.AccessFailedCount);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_passed_challenge_gives_the_stamp_it_began_with()
    {
        EnableMfa();
        var challengeStamp = _user.SecurityStamp;

        var result = await CreateService().VerifyChallengeAsync(_user.Id, challengeStamp, TotpCode, Cancellation);

        Assert.Equal(challengeStamp, result.Value.SecurityStamp);
    }

    [Fact]
    public async Task A_lockout_found_on_the_reread_is_told_as_a_lockout_and_not_as_a_lost_code()
    {
        EnableMfa();
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());
        _users.ReloadAsync(_user, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            SetStored<long?>(_user, nameof(User.LastTotpStep), Step - 1);
            SetStored<DateTimeOffset?>(_user, nameof(User.LockoutEnd), _clock.Now.AddMinutes(10));

            return true;
        });

        var result = await CreateService().VerifyChallengeAsync(_user.Id, _user.SecurityStamp, TotpCode, Cancellation);

        Assert.Equal([MfaErrors.TooManyAttempts], result.Errors);
        Assert.Equal(0, _user.AccessFailedCount);
    }

    [Fact]
    public async Task A_recovery_code_and_counted_failures_are_cleared_in_one_save_that_is_not_retried()
    {
        EnableMfa();
        SetStored(_user, nameof(User.AccessFailedCount), 2);
        SetStored<DateTimeOffset?>(_user, nameof(User.LastFailedAt), _clock.Now);

        var result = await CreateService().VerifyChallengeAsync(_user.Id, _user.SecurityStamp, _codes.Codes[0], Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, _user.AccessFailedCount);
        Assert.Equal(9, _user.RecoveryCodes.Count);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_challenge_that_lost_a_race_is_logged_without_a_wrong_code_entry()
    {
        EnableMfa();
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());

        await CreateService().VerifyChallengeAsync(_user.Id, _user.SecurityStamp, _codes.Codes[0], Cancellation);

        Assert.DoesNotContain(_logger.Entries, entry => entry.Message.Contains("Wrong", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_wrong_challenge_entry_is_logged_with_the_user_id_only()
    {
        EnableMfa();

        await CreateService().VerifyChallengeAsync(_user.Id, _user.SecurityStamp, "000000", Cancellation);

        Assert.Contains(_logger.Entries, entry => entry.Level == LogLevel.Information
            && entry.Message.Contains("Wrong", StringComparison.Ordinal)
            && entry.Message.Contains(_user.Id.ToString(), StringComparison.Ordinal));
        AssertLogsHold(["000000", Email, Secret]);
    }

    [Fact]
    public async Task A_challenge_whose_stamp_changed_or_whose_user_cannot_sign_in_or_has_no_mfa_means_signing_in_again()
    {
        EnableMfa();
        var service = CreateService();

        Assert.Equal([MfaErrors.SignInAgain], (await service.VerifyChallengeAsync(_user.Id, "old", TotpCode, Cancellation)).Errors);
        Assert.Equal([MfaErrors.SignInAgain], (await service.VerifyChallengeAsync(Guid.NewGuid(), "stamp", TotpCode, Cancellation)).Errors);

        _user.Deactivate();

        Assert.Equal([MfaErrors.SignInAgain], (await service.VerifyChallengeAsync(_user.Id, _user.SecurityStamp, TotpCode, Cancellation)).Errors);

        var other = User.Register("grace@example.com", StoredHash);
        _users.FindWithRecoveryCodesAsync(other.Id, Arg.Any<CancellationToken>()).Returns(other);

        Assert.Equal([MfaErrors.SignInAgain], (await service.VerifyChallengeAsync(other.Id, other.SecurityStamp, TotpCode, Cancellation)).Errors);
        Assert.Equal(0, _user.AccessFailedCount);
    }

    private MfaService CreateService() =>
        new(_users, _unitOfWork, _hasher, _totp, _qr, _branding, _lockout, _clock, _logger);

    private void EnableMfa() => _user.EnableMfa(Secret, _codes.Hashes, acceptedStep: Step - 1);

    private void AssertLogsHold(IEnumerable<string> forbidden)
    {
        foreach (var value in forbidden)
        {
            Assert.DoesNotContain(_logger.Entries, entry => entry.Message.Contains(value, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static void SetStored<T>(User user, string property, T value) =>
        typeof(User).GetProperty(property)!.SetValue(user, value);
}
