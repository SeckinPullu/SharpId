using FluentValidation;
using Mapster;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Common;
using SharpId.Domain.Entities;

namespace SharpId.Application.Roles;

/// <summary>Manages the roles that users hold and access tokens list.</summary>
public sealed class RoleService(
    IRoleRepository roles,
    IUnitOfWork unitOfWork,
    IValidator<RoleRequest> validator,
    TypeAdapterConfig mapping)
{
    public async Task<Result<Page<RoleDto>>> ListAsync(PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (page.Validate() is { Count: > 0 } errors)
        {
            return Result.Failure<Page<RoleDto>>(errors);
        }

        var stored = await roles.ListAsync(page, cancellationToken);

        return Result.Success(new Page<RoleDto>([.. stored.Items.Select(ToDto)], stored.Total));
    }

    public async Task<Result<RoleDto>> GetAsync(string name, CancellationToken cancellationToken = default)
    {
        var role = await FindAsync(name, cancellationToken);

        return role.IsSuccess ? Result.Success(ToDto(role.Value)) : Result.Failure<RoleDto>(role.Errors);
    }

    public async Task<Result<RoleDto>> CreateAsync(RoleRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Validation.ToErrors(await validator.ValidateAsync(request, cancellationToken)) is { Count: > 0 } errors)
        {
            return Result.Failure<RoleDto>(errors);
        }

        if (await roles.FindByNameAsync(request.Name!, cancellationToken) is not null)
        {
            return Result.Failure<RoleDto>(RoleErrors.Exists);
        }

        var role = Role.Create(request.Name!, request.Description);
        await roles.AddAsync(role, cancellationToken);

        // Another request may create a role with the same name between the check and the save.
        return await unitOfWork.TrySaveUniqueAsync(cancellationToken)
            ? Result.Success(ToDto(role))
            : Result.Failure<RoleDto>(RoleErrors.Exists);
    }

    /// <summary>Changes the description; the name stays, since tokens and resource servers match on it.</summary>
    public async Task<Result<RoleDto>> UpdateAsync(string name, RoleRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var role = await FindAsync(name, cancellationToken);

        if (!role.IsSuccess)
        {
            return Result.Failure<RoleDto>(role.Errors);
        }

        if (request.Name is not null && request.Name != name)
        {
            return Result.Failure<RoleDto>(RoleErrors.NameChanged);
        }

        if (Validation.ToErrors(await validator.ValidateAsync(request with { Name = name }, cancellationToken)) is { Count: > 0 } errors)
        {
            return Result.Failure<RoleDto>(errors);
        }

        role.Value.ChangeDescription(request.Description);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success(ToDto(role.Value));
    }

    /// <summary>Deletes the role, which removes it from every user that held it.</summary>
    public async Task<Result> DeleteAsync(string name, CancellationToken cancellationToken = default)
    {
        var role = await FindAsync(name, cancellationToken);

        if (!role.IsSuccess)
        {
            return role;
        }

        roles.Remove(role.Value);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }

    // A name no role can have finds nothing, so lookups match the same way whatever the database's collation.
    private async Task<Result<Role>> FindAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);

        return NameRules.IsRoleName(name) && await roles.FindByNameAsync(name, cancellationToken) is { } role
            ? Result.Success(role)
            : Result.Failure<Role>(RoleErrors.NotFound);
    }

    private RoleDto ToDto(Role role) => role.Adapt<RoleDto>(mapping);
}
