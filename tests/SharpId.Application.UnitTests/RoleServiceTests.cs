using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Common;
using SharpId.Application.Roles;
using SharpId.Domain.Entities;

namespace SharpId.Application.UnitTests;

public sealed class RoleServiceTests
{
    private readonly IRoleRepository _roles = Substitute.For<IRoleRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_role_is_created_with_its_description()
    {
        var result = await Service().CreateAsync(new RoleRequest { Name = "admin", Description = "Admins" }, Cancellation);

        Assert.Equal("Admins", result.Value.Description);
        await _roles.Received(1).AddAsync(Arg.Is<Role>(role => role.Name == "admin"), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("-admin")]
    [InlineData("")]
    public async Task A_malformed_name_is_rejected(string name) =>
        Assert.Equal(RoleErrors.InvalidCode, (await Service().CreateAsync(new RoleRequest { Name = name }, Cancellation)).Errors[0].Code);

    [Fact]
    public async Task A_taken_name_is_a_conflict()
    {
        _roles.FindByNameAsync("admin", Arg.Any<CancellationToken>()).Returns(Role.Create("admin", null));

        Assert.Equal([RoleErrors.Exists], (await Service().CreateAsync(new RoleRequest { Name = "admin" }, Cancellation)).Errors);
    }

    [Fact]
    public async Task A_name_taken_during_the_save_is_a_conflict()
    {
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new UniqueConstraintViolationException("taken"));

        Assert.Equal([RoleErrors.Exists], (await Service().CreateAsync(new RoleRequest { Name = "admin" }, Cancellation)).Errors);
    }

    [Fact]
    public async Task An_update_changes_the_description_only()
    {
        var role = Role.Create("admin", "Old");
        _roles.FindByNameAsync("admin", Arg.Any<CancellationToken>()).Returns(role);

        var result = await Service().UpdateAsync("admin", new RoleRequest { Description = "New" }, Cancellation);

        Assert.Equal("New", result.Value.Description);
        Assert.Equal("admin", role.Name);
    }

    [Fact]
    public async Task An_update_cannot_change_the_name()
    {
        _roles.FindByNameAsync("admin", Arg.Any<CancellationToken>()).Returns(Role.Create("admin", null));

        Assert.Equal([RoleErrors.NameChanged], (await Service().UpdateAsync("admin", new RoleRequest { Name = "root" }, Cancellation)).Errors);
    }

    [Fact]
    public async Task A_missing_role_is_not_found()
    {
        Assert.Equal(ErrorKind.NotFound, (await Service().GetAsync("admin", Cancellation)).Errors[0].Kind);
        Assert.Equal(ErrorKind.NotFound, (await Service().DeleteAsync("admin", Cancellation)).Errors[0].Kind);
    }

    [Fact]
    public async Task Deleting_removes_the_role()
    {
        var role = Role.Create("admin", null);
        _roles.FindByNameAsync("admin", Arg.Any<CancellationToken>()).Returns(role);

        Assert.True((await Service().DeleteAsync("admin", Cancellation)).IsSuccess);
        _roles.Received(1).Remove(role);
    }

    private RoleService Service() =>
        new(_roles, _unitOfWork, new RoleRequestValidator(), ApplicationRegistration.CreateMappingConfig());
}
