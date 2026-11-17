using FluentValidation;
using Mapster;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Common;
using SharpId.Application.Roles;
using SharpId.Domain;
using SharpId.Domain.Entities;

namespace SharpId.Application.Users;

/// <summary>Manages users and their roles for the Admin API.</summary>
public sealed class UserManagementService(
    IUserRepository users,
    RoleService roles,
    IUnitOfWork unitOfWork,
    IPasswordHasher passwordHasher,
    IConsentStore consents,
    IValidator<CreateUserRequest> createValidator,
    IValidator<UpdateUserRequest> updateValidator,
    IValidator<SetPasswordRequest> passwordValidator,
    TypeAdapterConfig mapping)
{
    /// <summary>Users in Id order, narrowed to an exact email and to the holders of a role when given.</summary>
    public async Task<Result<Page<UserDto>>> ListAsync(
        string? email, string? role, PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (page.Validate() is { Count: > 0 } errors)
        {
            return Result.Failure<Page<UserDto>>(errors);
        }

        var stored = await users.ListAsync(Text.OrNull(email), Text.OrNull(role), page, cancellationToken);

        return Result.Success(new Page<UserDto>([.. stored.Items.Select(ToDto)], stored.Total));
    }

    public async Task<Result<UserDto>> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var user = await FindAsync(id, cancellationToken);

        return user.IsSuccess ? Result.Success(ToDto(user.Value)) : Result.Failure<UserDto>(user.Errors);
    }

    /// <summary>Creates an active user, also while registration is off.</summary>
    public async Task<Result<UserDto>> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Validation.ToErrors(await createValidator.ValidateAsync(request, cancellationToken), UserErrors.InvalidCode) is { Count: > 0 } errors)
        {
            return Result.Failure<UserDto>(errors);
        }

        if (await users.FindByEmailAsync(request.Email!, cancellationToken) is not null)
        {
            return Result.Failure<UserDto>(UserErrors.EmailTaken);
        }

        var user = User.Create(request.Email!, request.Password is null ? null : passwordHasher.Hash(request.Password));
        user.UpdateProfile(request.FirstName, request.LastName, request.PhoneNumber);
        await users.AddAsync(user, cancellationToken);

        return await SaveAsync(user, cancellationToken);
    }

    /// <summary>Replaces the email and profile; a changed email must be confirmed again.</summary>
    public async Task<Result<UserDto>> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await FindAsync(id, cancellationToken);

        if (!user.IsSuccess)
        {
            return Result.Failure<UserDto>(user.Errors);
        }

        if (Validation.ToErrors(await updateValidator.ValidateAsync(request, cancellationToken), UserErrors.InvalidCode) is { Count: > 0 } errors)
        {
            return Result.Failure<UserDto>(errors);
        }

        if (await users.FindByEmailAsync(request.Email!, cancellationToken) is { } holder && holder.Id != id)
        {
            return Result.Failure<UserDto>(UserErrors.EmailTaken);
        }

        user.Value.ChangeEmail(request.Email!);
        user.Value.UpdateProfile(request.FirstName, request.LastName, request.PhoneNumber);

        return await SaveAsync(user.Value, cancellationToken);
    }

    /// <summary>Sets a new password; sessions and tokens stay.</summary>
    public async Task<Result> SetPasswordAsync(Guid id, SetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Validation.ToErrors(await passwordValidator.ValidateAsync(request, cancellationToken), UserErrors.InvalidCode) is { Count: > 0 } errors)
        {
            return Result.Failure(errors);
        }

        return await ChangeAsync(id, user => user.ChangePasswordHash(passwordHasher.Hash(request.Password!)), cancellationToken);
    }

    public Task<Result> ActivateAsync(Guid id, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, user => user.Activate(), cancellationToken);

    /// <summary>Stops the user from signing in; their next code or refresh exchange fails.</summary>
    public Task<Result> DeactivateAsync(Guid id, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, user => user.Deactivate(), cancellationToken);

    /// <summary>Deletes the user's consents and tokens, then the user, so a failure leaves no orphaned consent.</summary>
    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var user = await FindAsync(id, cancellationToken);

        if (!user.IsSuccess)
        {
            return user;
        }

        await consents.DeleteAllForUserAsync(id, cancellationToken);
        users.Remove(user.Value);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }

    /// <summary>The user's roles in name order.</summary>
    public async Task<Result<IReadOnlyList<RoleDto>>> ListRolesAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (await users.FindWithRolesAsync(id, cancellationToken) is not { } user)
        {
            return Result.Failure<IReadOnlyList<RoleDto>>(UserErrors.NotFound);
        }

        return Result.Success<IReadOnlyList<RoleDto>>(
            [.. user.Roles.OrderBy(role => role.Name, StringComparer.Ordinal).Select(role => role.Adapt<RoleDto>(mapping))]);
    }

    /// <summary>Gives the user the role; giving it again changes nothing.</summary>
    public Task<Result> AssignRoleAsync(Guid id, string roleName, CancellationToken cancellationToken = default) =>
        ChangeRolesAsync(id, roleName, (user, role) => user.AssignRole(role), cancellationToken);

    /// <summary>Takes the role away; taking away a role the user lacks changes nothing.</summary>
    public Task<Result> RemoveRoleAsync(Guid id, string roleName, CancellationToken cancellationToken = default) =>
        ChangeRolesAsync(id, roleName, (user, role) => user.RemoveRole(role), cancellationToken);

    private async Task<Result> ChangeRolesAsync(
        Guid id, string roleName, Func<User, Role, bool> change, CancellationToken cancellationToken)
    {
        if (await users.FindWithRolesAsync(id, cancellationToken) is not { } user)
        {
            return Result.Failure(UserErrors.NotFound);
        }

        var role = await roles.FindAsync(roleName, cancellationToken);

        if (!role.IsSuccess)
        {
            return role;
        }

        if (!change(user, role.Value))
        {
            return Result.Success();
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        // A concurrent request gave the same role first, which is the state this one asked for.
        catch (UniqueConstraintViolationException)
        {
        }

        return Result.Success();
    }

    private async Task<Result> ChangeAsync(Guid id, Action<User> change, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id, cancellationToken);

        if (!user.IsSuccess)
        {
            return user;
        }

        change(user.Value);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }

    private async Task<Result<User>> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await users.FindByIdAsync(id, cancellationToken) is { } user
            ? Result.Success(user)
            : Result.Failure<User>(UserErrors.NotFound);

    private async Task<Result<UserDto>> SaveAsync(User user, CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        // Another request took the same email between the check and the save.
        catch (UniqueConstraintViolationException)
        {
            return Result.Failure<UserDto>(UserErrors.EmailTaken);
        }

        return Result.Success(ToDto(user));
    }

    private UserDto ToDto(User user) => user.Adapt<UserDto>(mapping);
}
