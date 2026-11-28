using Mapster;
using SharpId.Domain.Entities;

namespace SharpId.Application.Users;

internal sealed class UserMappingRegister : IRegister
{
    public void Register(TypeAdapterConfig config) => config.NewConfig<User, UserDto>().Ignore(dto => dto.LockedUntil);
}
