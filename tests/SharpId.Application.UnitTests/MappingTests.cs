using Mapster;
using SharpId.Application.Roles;
using SharpId.Application.Users;
using SharpId.Domain.Entities;

namespace SharpId.Application.UnitTests;

public sealed class MappingTests
{
    [Fact]
    public void Mapping_configuration_compiles() => ApplicationRegistration.CreateMappingConfig().Compile();

    [Fact]
    public void User_maps_to_its_dto()
    {
        var user = User.Register("ada@example.com", "hash");

        var dto = user.Adapt<UserDto>(ApplicationRegistration.CreateMappingConfig());

        Assert.Equal(user.Id, dto.Id);
        Assert.Equal("ada@example.com", dto.Email);
        Assert.True(dto.IsActive);
        Assert.False(dto.EmailConfirmed);
    }

    [Fact]
    public void A_user_without_a_password_maps_with_its_profile()
    {
        var user = User.Create("ada@example.com", passwordHash: null);
        user.UpdateProfile("Ada", "Lovelace", "+905551234567");

        var dto = user.Adapt<UserDto>(ApplicationRegistration.CreateMappingConfig());

        Assert.False(dto.HasPassword);
        Assert.Equal("+905551234567", dto.PhoneNumber);
    }

    [Fact]
    public void The_dto_leaves_out_the_security_stamp_and_tokens() =>
        Assert.DoesNotContain(
            typeof(UserDto).GetProperties(),
            property => property.Name is nameof(User.SecurityStamp) or nameof(User.Tokens) or nameof(User.PasswordHash));

    [Fact]
    public void The_dto_leaves_out_the_failure_count_and_the_version() =>
        Assert.DoesNotContain(
            typeof(UserDto).GetProperties(),
            property => property.Name is nameof(User.AccessFailedCount) or nameof(User.LastFailedAt)
                or nameof(User.LockoutEnd) or nameof(User.Version));

    [Fact]
    public void The_dto_says_whether_mfa_is_on_and_keeps_the_secret_and_codes_to_itself()
    {
        var user = User.Register("ada@example.com", "hash");
        var config = ApplicationRegistration.CreateMappingConfig();

        Assert.False(user.Adapt<UserDto>(config).MfaEnabled);

        user.EnableMfa("JBSWY3DPEHPK3PXP", [new string('a', UserRecoveryCode.CodeHashLength)], acceptedStep: 1);

        Assert.True(user.Adapt<UserDto>(config).MfaEnabled);
        Assert.DoesNotContain(
            typeof(UserDto).GetProperties(),
            property => property.Name is nameof(User.TotpSecret) or nameof(User.LastTotpStep) or nameof(User.RecoveryCodes));
    }

    [Fact]
    public void Role_maps_to_its_dto() =>
        Assert.Equal("admin", Role.Create("admin", "Admins").Adapt<RoleDto>(ApplicationRegistration.CreateMappingConfig()).Name);
}
