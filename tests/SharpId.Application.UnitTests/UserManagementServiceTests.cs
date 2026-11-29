using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Common;
using SharpId.Application.Roles;
using SharpId.Application.Users;
using SharpId.Domain;
using SharpId.Domain.Entities;

namespace SharpId.Application.UnitTests;

public sealed class UserManagementServiceTests
{
    private const string Email = "ada@example.com";

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IRoleRepository _roles = Substitute.For<IRoleRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IPasswordHasher _hasher = Substitute.For<IPasswordHasher>();
    private readonly IUserGrantStore _grants = Substitute.For<IUserGrantStore>();
    private readonly TestLogger<UserManagementService> _logger = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));

    public UserManagementServiceTests() => _hasher.Hash(Arg.Any<string>()).Returns(call => "hash:" + call.Arg<string>());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_user_is_created_active_with_a_hashed_password_and_a_profile()
    {
        var result = await Service().CreateAsync(
            new CreateUserRequest { Email = Email, Password = "Sharp-Id-2026", FirstName = "Ada", PhoneNumber = "+905551234567" }, Cancellation);

        Assert.True(result.Value.IsActive);
        Assert.True(result.Value.HasPassword);
        Assert.False(result.Value.EmailConfirmed);
        await _users.Received(1).AddAsync(
            Arg.Is<User>(user => user.PasswordHash == "hash:Sharp-Id-2026" && user.FirstName == "Ada"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_user_without_a_password_is_created_without_a_hash()
    {
        var result = await Service().CreateAsync(new CreateUserRequest { Email = Email }, Cancellation);

        Assert.False(result.Value.HasPassword);
        _hasher.DidNotReceiveWithAnyArgs().Hash(default!);
    }

    [Fact]
    public async Task A_taken_email_is_a_conflict()
    {
        _users.FindByEmailAsync(Email, Arg.Any<CancellationToken>()).Returns(User.Register(Email, "hash"));

        var result = await Service().CreateAsync(new CreateUserRequest { Email = Email }, Cancellation);

        Assert.Equal([UserErrors.EmailTaken], result.Errors);
        Assert.Equal(ErrorKind.Conflict, result.Errors[0].Kind);
    }

    [Fact]
    public async Task Validation_failures_share_one_code()
    {
        var result = await Service().CreateAsync(new CreateUserRequest { Email = "nope", PhoneNumber = "123" }, Cancellation);

        Assert.All(result.Errors, error => Assert.Equal(UserErrors.InvalidCode, error.Code));
        Assert.Equal(2, result.Errors.Count);
    }

    [Fact]
    public async Task An_update_replaces_the_profile_and_clears_left_out_values()
    {
        var user = Stored();
        user.UpdateProfile("Ada", "Lovelace", "+905551234567");

        var result = await Service().UpdateAsync(user.Id, new UpdateUserRequest { Email = Email, FirstName = "Augusta" }, Cancellation);

        Assert.Equal("Augusta", result.Value.FirstName);
        Assert.Null(result.Value.LastName);
        Assert.Null(result.Value.PhoneNumber);
    }

    [Fact]
    public async Task An_update_to_an_email_another_user_holds_is_a_conflict()
    {
        var user = Stored();
        _users.FindByEmailAsync("grace@example.com", Arg.Any<CancellationToken>()).Returns(User.Register("grace@example.com", "hash"));

        var result = await Service().UpdateAsync(user.Id, new UpdateUserRequest { Email = "grace@example.com" }, Cancellation);

        Assert.Equal([UserErrors.EmailTaken], result.Errors);
    }

    [Fact]
    public async Task An_update_keeping_the_own_email_is_no_conflict()
    {
        var user = Stored();
        _users.FindByEmailAsync(Email, Arg.Any<CancellationToken>()).Returns(user);

        Assert.True((await Service().UpdateAsync(user.Id, new UpdateUserRequest { Email = Email }, Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task Deleting_removes_the_grants_before_the_user()
    {
        var user = Stored();

        Assert.True((await Service().DeleteAsync(user.Id, Cancellation)).IsSuccess);

        Received.InOrder(() =>
        {
            _grants.DeleteAllAsync(user.Id, Arg.Any<CancellationToken>());
            _users.Remove(user);
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Changes_to_a_missing_user_are_not_found()
    {
        var service = Service();
        var id = Guid.NewGuid();

        Assert.Equal([UserErrors.NotFound], (await service.DeactivateAsync(id, Cancellation)).Errors);
        Assert.Equal([UserErrors.NotFound], (await service.DeleteAsync(id, Cancellation)).Errors);
        Assert.Equal([UserErrors.NotFound], (await service.AssignRoleAsync(id, "admin", Cancellation)).Errors);
        await _grants.DidNotReceiveWithAnyArgs().DeleteAllAsync(default, Cancellation);
    }

    [Fact]
    public async Task Setting_a_password_replaces_the_hash_renews_the_stamp_and_then_revokes_the_tokens()
    {
        var user = Stored();
        var stamp = user.SecurityStamp;

        Assert.True((await Service().SetPasswordAsync(user.Id, new SetPasswordRequest("Sharp-Id-2027"), Cancellation)).IsSuccess);
        Assert.Equal("hash:Sharp-Id-2027", user.PasswordHash);
        Assert.NotEqual(stamp, user.SecurityStamp);
        Received.InOrder(() =>
        {
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
            _grants.RevokeTokensAsync(user.Id, Arg.Any<CancellationToken>());
        });
        await _grants.DidNotReceiveWithAnyArgs().DeleteAllAsync(default, Cancellation);
    }

    [Fact]
    public async Task Revocation_ignores_the_request_cancellation()
    {
        var user = Stored();
        using var request = new CancellationTokenSource();

        await Service().SetPasswordAsync(user.Id, new SetPasswordRequest("Sharp-Id-2027"), request.Token);

        await _grants.Received(1).RevokeTokensAsync(user.Id, CancellationToken.None);
        await _grants.DidNotReceive().RevokeTokensAsync(user.Id, request.Token);
    }

    [Fact]
    public async Task A_failed_revocation_is_logged_as_an_error_and_the_password_stays_set()
    {
        var user = Stored();
        _grants.RevokeTokensAsync(user.Id, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("store down"));

        var result = await Service().SetPasswordAsync(user.Id, new SetPasswordRequest("Sharp-Id-2027"), Cancellation);

        Assert.True(result.IsSuccess);
        Assert.Equal("hash:Sharp-Id-2027", user.PasswordHash);
        var entry = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains(user.Id.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Email, entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_rejected_password_revokes_nothing()
    {
        var user = Stored();

        Assert.False((await Service().SetPasswordAsync(user.Id, new SetPasswordRequest("weak"), Cancellation)).IsSuccess);
        Assert.False((await Service().SetPasswordAsync(Guid.NewGuid(), new SetPasswordRequest("Sharp-Id-2027"), Cancellation)).IsSuccess);
        await _grants.DidNotReceiveWithAnyArgs().RevokeTokensAsync(default, Cancellation);
    }

    [Fact]
    public async Task Assigning_a_role_twice_saves_once()
    {
        var user = Stored();
        _users.FindWithRolesAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _roles.FindByNameAsync("admin", Arg.Any<CancellationToken>()).Returns(Role.Create("admin", null));
        var service = Service();

        Assert.True((await service.AssignRoleAsync(user.Id, "admin", Cancellation)).IsSuccess);
        Assert.True((await service.AssignRoleAsync(user.Id, "admin", Cancellation)).IsSuccess);

        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        Assert.Single(user.Roles);
    }

    [Fact]
    public async Task An_unknown_role_is_not_found()
    {
        var user = Stored();
        _users.FindWithRolesAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);

        Assert.Equal([RoleErrors.NotFound], (await Service().AssignRoleAsync(user.Id, "admin", Cancellation)).Errors);
    }

    [Fact]
    public async Task The_roles_list_in_name_order()
    {
        var user = TestUsers.With(roles: ["writer", "admin"]);
        _users.FindWithRolesAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);

        var roles = await Service().ListRolesAsync(user.Id, Cancellation);

        Assert.Equal(["admin", "writer"], roles.Value.Select(role => role.Name));
    }

    [Fact]
    public async Task A_role_name_no_role_can_have_finds_nothing_without_asking_the_database()
    {
        var user = Stored();
        _users.FindWithRolesAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);

        Assert.Equal([RoleErrors.NotFound], (await Service().AssignRoleAsync(user.Id, "Admin", Cancellation)).Errors);
        Assert.Empty((await Service().ListAsync(new UserFilter(Role: "Admin"), new PageRequest(), Cancellation)).Value.Items);
        await _roles.DidNotReceiveWithAnyArgs().FindByNameAsync(default!, Cancellation);
        await _users.DidNotReceiveWithAnyArgs().ListAsync(default!, default!, Cancellation);
    }

    [Fact]
    public async Task A_removal_that_a_concurrent_removal_beat_still_succeeds()
    {
        var user = TestUsers.With(roles: ["admin"]);
        _users.FindWithRolesAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _roles.FindByNameAsync("admin", Arg.Any<CancellationToken>()).Returns(user.Roles.Single());
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException("gone"));

        Assert.True((await Service().RemoveRoleAsync(user.Id, "admin", Cancellation)).IsSuccess);
    }

    [Fact]
    public async Task Unlocking_lifts_the_lockout_and_forgets_the_failures()
    {
        var user = Stored();
        LockOut(user);

        Assert.True((await Service().UnlockAsync(user.Id, Cancellation)).IsSuccess);

        Assert.False(user.IsLockedOut(_clock.Now));
        Assert.Equal(0, user.AccessFailedCount);
        Assert.Null(user.LastFailedAt);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Unlocking_a_missing_user_is_not_found()
    {
        Assert.Equal([UserErrors.NotFound], (await Service().UnlockAsync(Guid.NewGuid(), Cancellation)).Errors);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Resetting_mfa_removes_the_authenticator_and_the_codes_and_renews_the_stamp_and_logs_the_user_id()
    {
        var user = Stored();
        user.EnableMfa("JBSWY3DPEHPK3PXP", [new string('a', UserRecoveryCode.CodeHashLength)], acceptedStep: 1);
        _users.FindWithRecoveryCodesAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        var stamp = user.SecurityStamp;

        Assert.True((await Service().ResetMfaAsync(user.Id, Cancellation)).IsSuccess);

        Assert.False(user.MfaEnabled);
        Assert.Empty(user.RecoveryCodes);
        Assert.NotEqual(stamp, user.SecurityStamp);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        var entry = Assert.Single(_logger.Entries);
        Assert.Contains(user.Id.ToString(), entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Resetting_mfa_that_is_off_succeeds_without_a_write_or_a_new_stamp()
    {
        var user = Stored();
        _users.FindWithRecoveryCodesAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        var stamp = user.SecurityStamp;

        Assert.True((await Service().ResetMfaAsync(user.Id, Cancellation)).IsSuccess);

        Assert.Equal(stamp, user.SecurityStamp);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Resetting_mfa_of_a_missing_user_is_not_found()
    {
        Assert.Equal([UserErrors.NotFound], (await Service().ResetMfaAsync(Guid.NewGuid(), Cancellation)).Errors);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_user_reads_as_having_mfa_on_or_off()
    {
        var user = Stored();
        var service = Service();

        Assert.False((await service.GetAsync(user.Id, Cancellation)).Value.MfaEnabled);

        user.EnableMfa("JBSWY3DPEHPK3PXP", [new string('a', UserRecoveryCode.CodeHashLength)], acceptedStep: 1);

        Assert.True((await service.GetAsync(user.Id, Cancellation)).Value.MfaEnabled);
    }

    [Fact]
    public async Task A_user_reads_as_locked_until_the_lockout_ends()
    {
        var user = Stored();
        var lockoutEnd = LockOut(user);
        var service = Service();

        var locked = await service.GetAsync(user.Id, Cancellation);
        _clock.Now = lockoutEnd;
        var ended = await service.GetAsync(user.Id, Cancellation);

        Assert.Equal(lockoutEnd, locked.Value.LockedUntil);
        Assert.Null(ended.Value.LockedUntil);
    }

    [Fact]
    public async Task A_user_with_failures_below_the_limit_reads_as_not_locked()
    {
        var user = Stored();
        user.RecordFailedSignIn(_clock.Now, new LockoutPolicy(5, TimeSpan.FromHours(1), TimeSpan.FromMinutes(15)));

        Assert.Null((await Service().GetAsync(user.Id, Cancellation)).Value.LockedUntil);
    }

    private DateTimeOffset LockOut(User user)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            user.RecordFailedSignIn(_clock.Now, new LockoutPolicy(3, TimeSpan.FromHours(1), TimeSpan.FromMinutes(15)));
        }

        return _clock.Now.AddMinutes(15);
    }

    private User Stored()
    {
        var user = User.Register(Email, "hash");
        _users.FindByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);

        return user;
    }

    private UserManagementService Service()
    {
        var mapping = ApplicationRegistration.CreateMappingConfig();

        return new UserManagementService(
            _users,
            _roles,
            _unitOfWork,
            _hasher,
            _grants,
            new CreateUserRequestValidator(),
            new UpdateUserRequestValidator(),
            new SetPasswordRequestValidator(),
            mapping,
            _clock,
            _logger);
    }
}
