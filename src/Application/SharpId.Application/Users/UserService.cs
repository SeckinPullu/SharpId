using FluentValidation;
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
    AccountEmailService emails,
    RegistrationOptions registration,
    LockoutOptions lockout,
    IValidator<EmailAvailabilityRequest> availabilityValidator,
    IValidator<RegisterUserRequest> registerValidator,
    IValidator<SignInRequest> signInValidator,
    TimeProvider timeProvider,
    ILogger<UserService> logger)
{
    private readonly UserWrites _writes = new(users, unitOfWork, lockout, logger);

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

    /// <summary>Registers a user and sends the confirmation link while email is on.</summary>
    public async Task<Result<AuthenticatedUser>> RegisterAsync(RegisterUserRequest request, CancellationToken cancellationToken = default)
    {
        if (!RegistrationEnabled)
        {
            return Result.Failure<AuthenticatedUser>(UserErrors.RegistrationDisabled);
        }

        var validation = await registerValidator.ValidateAsync(request, cancellationToken);

        if (!validation.IsValid)
        {
            return Result.Failure<AuthenticatedUser>(ToErrors(validation));
        }

        if (await users.FindByEmailAsync(request.Email!, cancellationToken) is not null)
        {
            return Result.Failure<AuthenticatedUser>(UserErrors.EmailTaken);
        }

        var user = User.Register(request.Email!, passwordHasher.Hash(request.Password!));
        var confirmation = emails.PrepareConfirmation(user);
        await users.AddAsync(user, cancellationToken);

        // Another request may register the same address between the check and the save.
        if (!await unitOfWork.TrySaveUniqueAsync(cancellationToken))
        {
            return Result.Failure<AuthenticatedUser>(UserErrors.EmailTaken);
        }

        logger.LogInformation("User {UserId} registered", user.Id);

        if (confirmation is not null)
        {
            await emails.QueueAsync(confirmation, cancellationToken);
        }

        return Result.Success(Authenticated(user));
    }

    /// <summary>Checks credentials, failing the same way for unknown, wrong, inactive and locked out.</summary>
    public async Task<Result<AuthenticatedUser>> SignInAsync(SignInRequest request, CancellationToken cancellationToken = default)
    {
        var validation = await signInValidator.ValidateAsync(request, cancellationToken);

        if (!validation.IsValid)
        {
            return Result.Failure<AuthenticatedUser>(ToErrors(validation));
        }

        var user = await users.FindByEmailAsync(request.Email!, cancellationToken);

        if (user is null)
        {
            passwordHasher.SimulateVerification(request.Password!);
            logger.LogInformation("Sign-in failed for an unknown email");

            return Result.Failure<AuthenticatedUser>(UserErrors.InvalidCredentials);
        }

        // Fails like an unknown email, so a user created without a password cannot be told apart.
        if (user.PasswordHash is null)
        {
            passwordHasher.SimulateVerification(request.Password!);
            logger.LogInformation("Sign-in failed for user {UserId}, who has no password", user.Id);

            return Result.Failure<AuthenticatedUser>(UserErrors.InvalidCredentials);
        }

        var now = timeProvider.GetUtcNow();

        // The password is not checked during a lockout, and the answer and its hashing time match an unknown email.
        if (user.IsLockedOut(now))
        {
            passwordHasher.SimulateVerification(request.Password!);
            logger.LogInformation("Sign-in attempt for user {UserId} during a lockout", user.Id);

            return Result.Failure<AuthenticatedUser>(UserErrors.InvalidCredentials);
        }

        var verification = passwordHasher.Verify(user.PasswordHash, request.Password!);

        if (verification == PasswordVerification.Failed)
        {
            logger.LogInformation("Sign-in failed for user {UserId} with a wrong password", user.Id);

            if (user.IsActive)
            {
                await _writes.RecordFailureAsync(user, now, cancellationToken);
            }

            return Result.Failure<AuthenticatedUser>(UserErrors.InvalidCredentials);
        }

        if (!user.IsActive)
        {
            logger.LogInformation("Sign-in rejected for inactive user {UserId}", user.Id);

            return Result.Failure<AuthenticatedUser>(UserErrors.InvalidCredentials);
        }

        if (!await CompleteSignInAsync(user, verification, request.Password!, now, cancellationToken))
        {
            logger.LogInformation("Sign-in of user {UserId} lost to a concurrent change of the user", user.Id);

            return Result.Failure<AuthenticatedUser>(UserErrors.InvalidCredentials);
        }

        var authenticated = Authenticated(user);

        // Told only after the right password, so the answer reveals nothing about the account to anyone else.
        if (authenticated.MustConfirmEmail)
        {
            logger.LogInformation("Sign-in of user {UserId} waits for email confirmation", user.Id);
        }
        else if (authenticated.MustChallengeMfa)
        {
            logger.LogInformation("Sign-in of user {UserId} waits for the MFA challenge", user.Id);
        }
        else
        {
            logger.LogInformation("User {UserId} signed in", user.Id);
        }

        return Result.Success(authenticated);
    }

    /// <summary>Clears counted failures and upgrades an outdated hash, returning false when a change to the user voids the sign-in.</summary>
    private async Task<bool> CompleteSignInAsync(
        User user, PasswordVerification verification, string password, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var verifiedHash = user.PasswordHash;
        var verifiedStamp = user.SecurityStamp;
        var upgradedHash = verification == PasswordVerification.SuccessRehashNeeded ? passwordHasher.Hash(password) : null;
        var valid = true;

        var saved = await _writes.SaveWithRetryAsync(
            user,
            current =>
            {
                // A renewed stamp ends every session, so a sign-in that was checked against the old one must not start another.
                // A lockout that concurrent failures started since the check wins over this sign-in too.
                if (current.SecurityStamp != verifiedStamp || !current.IsActive || current.IsLockedOut(now))
                {
                    valid = false;

                    return false;
                }

                // A user with MFA keeps the count until the challenge is passed, so a known password does not reset the guesses at codes.
                var changed = !current.MfaEnabled && current.ClearAccessFailures();

                // A concurrent sign-in may have upgraded the hash already.
                if (upgradedHash is not null && current.PasswordHash == verifiedHash)
                {
                    current.UpgradePasswordHash(upgradedHash);
                    changed = true;
                }

                return changed;
            },
            UserWrites.SuccessRetries,
            cancellationToken);

        if (saved && valid && upgradedHash is not null && user.PasswordHash == upgradedHash)
        {
            logger.LogInformation("Password hash upgraded for user {UserId}", user.Id);
        }

        return saved && valid;
    }

    // Email confirmation comes first, so a user who still has to confirm learns nothing about MFA.
    private AuthenticatedUser Authenticated(User user)
    {
        var mustConfirmEmail = emails.ConfirmationRequired && !user.EmailConfirmed;

        return new(user.Id, user.SecurityStamp, mustConfirmEmail, MustChallengeMfa: !mustConfirmEmail && user.MfaEnabled);
    }

    private static IEnumerable<Error> ToErrors(FluentValidation.Results.ValidationResult validation) =>
        validation.Errors.Select(failure => new Error(failure.ErrorCode, failure.ErrorMessage, failure.PropertyName));
}
