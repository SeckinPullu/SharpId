using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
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
    private readonly RegistrationOptions _registration = new();

    public UserServiceTests() => _hasher.Hash(Arg.Any<string>()).Returns(call => "hash:" + call.Arg<string>());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_saves_a_new_user_with_a_hashed_password()
    {
        var result = await CreateService().RegisterAsync(new RegisterUserRequest(Email, Password, Password), Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal(Email, result.Value.Email);
        await _users.Received(1).AddAsync(
            Arg.Is<User>(user => user.Email == Email && user.PasswordHash == "hash:" + Password && user.Id == result.Value.Id),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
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
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sign_in_upgrades_an_outdated_hash()
    {
        var user = GivenUser(PasswordVerification.SuccessRehashNeeded);

        var result = await CreateService().SignInAsync(new SignInRequest(Email, Password), Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal("hash:" + Password, user.PasswordHash);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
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
            _registration,
            new EmailAvailabilityRequestValidator(),
            new RegisterUserRequestValidator(),
            new SignInRequestValidator(),
            ApplicationRegistration.CreateMappingConfig(),
            NullLogger<UserService>.Instance);
}
