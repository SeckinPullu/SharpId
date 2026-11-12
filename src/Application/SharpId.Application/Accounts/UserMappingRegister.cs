using Mapster;
using SharpId.Domain.Entities;

namespace SharpId.Application.Accounts;

internal sealed class UserMappingRegister : IRegister
{
    public void Register(TypeAdapterConfig config) => config.NewConfig<User, UserDto>();
}
