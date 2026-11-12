using Mapster;
using SharpId.Application.Accounts;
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
}
