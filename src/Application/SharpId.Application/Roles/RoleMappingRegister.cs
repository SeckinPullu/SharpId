using Mapster;
using SharpId.Domain.Entities;

namespace SharpId.Application.Roles;

internal sealed class RoleMappingRegister : IRegister
{
    public void Register(TypeAdapterConfig config) => config.NewConfig<Role, RoleDto>();
}
