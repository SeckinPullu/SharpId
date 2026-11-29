using FluentValidation;
using Mapster;
using Microsoft.Extensions.Logging;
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
    IRoleRepository roles,
    IUnitOfWork unitOfWork,
    IPasswordHasher passwordHasher,
    IUserGrantStore grants,
    IValidator<CreateUserRequest> createValidator,
    IValidator<UpdateUserRequest> updateValidator,
    IValidator<SetPasswordRequest> passwordValidator,
    TypeAdapterConfig mapping,
    TimeProvider timeProvider,
    ILogger<UserManagementService> logger)
{
    /// <summary>Users in Id order that match the filter; a role name no role can have matches nobody.</summary>
    public async Task<Result<Page<UserDto>>> ListAsync(UserFilter filter, PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(page);

        if (page.Validate() is { Count: > 0 } errors)
        {
            return Result.Failure<Page<UserDto>>(errors);
        }

        var role = Text.OrNull(filter.Role);

        if (role is not null && !NameRules.IsRoleName(role))
        {
            return Result.Success(new Page<UserDto>([], 0));
        }

        var stored = await users.ListAsync(new UserFilter(Text.OrNull(filter.Email), role), page, cancellationToken);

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

    /// <summary>Sets a new password, which ends the user's sessions and revokes their tokens; consents stay.</summary>
    public async Task<Result> SetPasswordAsync(Guid id, SetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Validation.ToErrors(await passwordValidator.ValidateAsync(request, cancellationToken), UserErrors.InvalidCode) is { Count: > 0 } errors)
        {
            return Result.Failure(errors);
        }

        var changed = await ChangeAsync(id, user => user.SetPassword(passwordHasher.Hash(request.Password!)), cancellationToken);

        if (changed.IsSuccess)
        {
            await grants.RevokeAfterPasswordChangeAsync(id, logger);
        }

        return changed;
    }

    public Task<Result> ActivateAsync(Guid id, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, user => user.Activate(), cancellationToken);

    /// <summary>Lifts a lockout and forgets counted failures, so the user has every attempt again.</summary>
    public Task<Result> UnlockAsync(Guid id, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, user => user.Unlock(), cancellationToken);

    /// <summary>Removes the authenticator and the recovery codes, ending the user's other sessions only when MFA was on; the Admin API cannot turn it on.</summary>
    public async Task<Result> ResetMfaAsync(Guid id, CancellationToken cancellationToken = default)
    {
        // The recovery codes must be loaded to be removed with the secret.
        if (await users.FindWithRecoveryCodesAsync(id, cancellationToken) is not { } user)
        {
            return Result.Failure(UserErrors.NotFound);
        }

        if (user.ResetMfa())
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            logger.LogInformation("MFA reset for user {UserId}", id);
        }

        return Result.Success();
    }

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

        await grants.DeleteAllAsync(id, cancellationToken);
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

        return Result.Success<IReadOnlyList<RoleDto>>([.. user.RolesByName().Select(role => role.Adapt<RoleDto>(mapping))]);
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

        // A name no role can have finds nothing, so lookups match the same way whatever the database's collation.
        if (!NameRules.IsRoleName(roleName) || await roles.FindByNameAsync(roleName, cancellationToken) is not { } role)
        {
            return Result.Failure(RoleErrors.NotFound);
        }

        if (!change(user, role))
        {
            return Result.Success();
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        // A concurrent request made the same change first, which leaves the state this one asked for.
        catch (Exception exception) when (exception is UniqueConstraintViolationException or ConcurrencyConflictException)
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

    // Another request may take the same email between the check and the save.
    private async Task<Result<UserDto>> SaveAsync(User user, CancellationToken cancellationToken) =>
        await unitOfWork.TrySaveUniqueAsync(cancellationToken)
            ? Result.Success(ToDto(user))
            : Result.Failure<UserDto>(UserErrors.EmailTaken);

    // The lockout state depends on the time of the read, which a mapping cannot know.
    private UserDto ToDto(User user) => user.Adapt<UserDto>(mapping) with { LockedUntil = user.LockedUntil(timeProvider.GetUtcNow()) };
}
