using FluentValidation;
using Mapster;
using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Common;
using SharpId.Application.Options;
using SharpId.Domain.Entities;

namespace SharpId.Application.Users;

/// <summary>Registers users and checks their credentials.</summary>
public sealed class UserService(
    IUserRepository users,
    IUnitOfWork unitOfWork,
    IPasswordHasher passwordHasher,
    RegistrationOptions registration,
    IValidator<EmailAvailabilityRequest> availabilityValidator,
    IValidator<RegisterUserRequest> registerValidator,
    IValidator<SignInRequest> signInValidator,
    TypeAdapterConfig mapping,
    ILogger<UserService> logger)
{
    public bool RegistrationEnabled => registration.Enabled;

    /// <summary>True when the address is well formed and no user, active or not, holds it.</summary>
    public async Task<bool> IsEmailAvailableAsync(EmailAvailabilityRequest request, CancellationToken cancellationToken = default)
    {
        if (!RegistrationEnabled || !(await availabilityValidator.ValidateAsync(request, cancellationToken)).IsValid)
        {
            return false;
        }

        return await users.FindByEmailAsync(request.Email!, cancellationToken) is null;
    }

    public async Task<Result<UserDto>> RegisterAsync(RegisterUserRequest request, CancellationToken cancellationToken = default)
    {
        if (!RegistrationEnabled)
        {
            return Result.Failure<UserDto>(UserErrors.RegistrationDisabled);
        }

        var validation = await registerValidator.ValidateAsync(request, cancellationToken);

        if (!validation.IsValid)
        {
            return Result.Failure<UserDto>(ToErrors(validation));
        }

        if (await users.FindByEmailAsync(request.Email!, cancellationToken) is not null)
        {
            return Result.Failure<UserDto>(UserErrors.EmailTaken);
        }

        var user = User.Register(request.Email!, passwordHasher.Hash(request.Password!));
        await users.AddAsync(user, cancellationToken);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        // Another request registered the same address between the check and the save.
        catch (UniqueConstraintViolationException)
        {
            return Result.Failure<UserDto>(UserErrors.EmailTaken);
        }

        logger.LogInformation("User {UserId} registered", user.Id);

        return Result.Success(user.Adapt<UserDto>(mapping));
    }

    /// <summary>Checks credentials; unknown, wrong and inactive all fail the same way.</summary>
    public async Task<Result<UserDto>> SignInAsync(SignInRequest request, CancellationToken cancellationToken = default)
    {
        var validation = await signInValidator.ValidateAsync(request, cancellationToken);

        if (!validation.IsValid)
        {
            return Result.Failure<UserDto>(ToErrors(validation));
        }

        var user = await users.FindByEmailAsync(request.Email!, cancellationToken);

        if (user is null)
        {
            passwordHasher.SimulateVerification(request.Password!);
            logger.LogInformation("Sign-in failed for an unknown email");

            return Result.Failure<UserDto>(UserErrors.InvalidCredentials);
        }

        // Fails like an unknown email, so a user created without a password cannot be told apart.
        if (user.PasswordHash is null)
        {
            passwordHasher.SimulateVerification(request.Password!);
            logger.LogInformation("Sign-in failed for user {UserId}, who has no password", user.Id);

            return Result.Failure<UserDto>(UserErrors.InvalidCredentials);
        }

        var verification = passwordHasher.Verify(user.PasswordHash, request.Password!);

        if (verification == PasswordVerification.Failed)
        {
            logger.LogInformation("Sign-in failed for user {UserId} with a wrong password", user.Id);

            return Result.Failure<UserDto>(UserErrors.InvalidCredentials);
        }

        if (!user.IsActive)
        {
            logger.LogInformation("Sign-in rejected for inactive user {UserId}", user.Id);

            return Result.Failure<UserDto>(UserErrors.InvalidCredentials);
        }

        if (verification == PasswordVerification.SuccessRehashNeeded)
        {
            user.ChangePasswordHash(passwordHasher.Hash(request.Password!));
            await unitOfWork.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Password hash upgraded for user {UserId}", user.Id);
        }

        logger.LogInformation("User {UserId} signed in", user.Id);

        return Result.Success(user.Adapt<UserDto>(mapping));
    }

    private static IEnumerable<Error> ToErrors(FluentValidation.Results.ValidationResult validation) =>
        validation.Errors.Select(failure => new Error(failure.ErrorCode, failure.ErrorMessage, failure.PropertyName));
}
