using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Email;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Users;
using SharpId.Application.Options;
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
            _sender.SendAsync(new AccountEmail(UserTokenPurpose.EmailConfirmation, added.Id, Email, "token-1"), Arg.Any<CancellationToken>());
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
            new EmailAvailabilityRequestValidator(),
            new RegisterUserRequestValidator(),
            new SignInRequestValidator(),
            NullLogger<UserService>.Instance);
}
