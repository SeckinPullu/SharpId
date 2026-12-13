using System.Globalization;
using FluentValidation;
using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Email;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Common;
using SharpId.Application.Options;
using SharpId.Domain.Entities;

namespace SharpId.Application.Users;

/// <summary>Sends confirmation and password reset links, and acts on them when they come back.</summary>
public sealed class AccountEmailService(
    IUserRepository users,
    IUnitOfWork unitOfWork,
    IUserTokenGenerator tokenGenerator,
    IEmailSender sender,
    IPasswordHasher passwordHasher,
    IUserGrantStore grants,
    EmailOptions options,
    IValidator<ForgotPasswordRequest> forgotValidator,
    IValidator<ResetPasswordRequest> resetValidator,
    TimeProvider timeProvider,
    ILogger<AccountEmailService> logger)
{
    /// <summary>The shortest time between two emails a visitor can ask for, per user and purpose.</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(1);

    // Tokens are 43 characters; anything far longer is not worth hashing.
    private const int MaxTokenLength = 128;

    public bool Enabled => options.Enabled;

    public bool ConfirmationRequired => options.RequireConfirmation;

    /// <summary>Sends a new confirmation link unless the user is unknown, inactive, already confirmed or was sent one within the cooldown.</summary>
    public async Task ResendConfirmationAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (!Enabled || await users.FindByIdAsync(userId, cancellationToken) is not { IsActive: true, EmailConfirmed: false } user)
        {
            logger.LogInformation("No confirmation email resent for user {UserId}, who needs none", userId);

            return;
        }

        await TrySendWithCooldownAsync(user, UserTokenPurpose.EmailConfirmation, cancellationToken);
    }

    /// <summary>Sends a reset link to an active user with this email, passwordless ones included; the answer never tells whether one exists.</summary>
    public async Task<Result> ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!Enabled)
        {
            return Result.Failure(UserErrors.EmailDisabled);
        }

        if (Validation.ToErrors(await forgotValidator.ValidateAsync(request, cancellationToken)) is { Count: > 0 } errors)
        {
            return Result.Failure(errors);
        }

        if (await users.FindByEmailAsync(request.Email!, cancellationToken) is not { IsActive: true } user)
        {
            logger.LogInformation("No password reset email sent for an unknown or inactive email");

            return Result.Success();
        }

        await TrySendWithCooldownAsync(user, UserTokenPurpose.PasswordReset, cancellationToken);

        return Result.Success();
    }

    /// <summary>Confirms the email of the user the token was sent to and uses the token up.</summary>
    public async Task<Result> ConfirmEmailAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (await FindTokenHolderAsync(token, cancellationToken) is not { } holder
            || !holder.User.ConsumeToken(UserTokenPurpose.EmailConfirmation, holder.TokenHash, timeProvider.GetUtcNow()))
        {
            return Result.Failure(UserErrors.InvalidLink);
        }

        holder.User.ConfirmEmail();

        if (!await TrySaveConsumedAsync(cancellationToken))
        {
            return Result.Failure(UserErrors.InvalidLink);
        }

        logger.LogInformation("User {UserId} confirmed their email", holder.User.Id);

        return Result.Success();
    }

    /// <summary>Sets the password chosen through a reset link, which also confirms the email and ends every session.</summary>
    public async Task<Result> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!Enabled)
        {
            return Result.Failure(UserErrors.EmailDisabled);
        }

        if (await FindTokenHolderAsync(request.Token, cancellationToken) is not { } holder)
        {
            return Result.Failure(UserErrors.InvalidLink);
        }

        if (Validation.ToErrors(await resetValidator.ValidateAsync(request, cancellationToken)) is { Count: > 0 } errors)
        {
            return Result.Failure(errors);
        }

        var user = holder.User;

        if (!user.ConsumeToken(UserTokenPurpose.PasswordReset, holder.TokenHash, timeProvider.GetUtcNow()))
        {
            return Result.Failure(UserErrors.InvalidLink);
        }

        user.SetPassword(passwordHasher.Hash(request.Password!));

        // The link arrived in the inbox, which proves the address as well as a confirmation link does.
        user.ConfirmEmail();

        if (!await TrySaveConsumedAsync(cancellationToken))
        {
            return Result.Failure(UserErrors.InvalidLink);
        }

        await grants.RevokeAfterPasswordChangeAsync(user.Id, logger);
        logger.LogInformation("User {UserId} reset their password", user.Id);

        return Result.Success();
    }

    /// <summary>Sends a confirmation link for an admin, without the cooldown.</summary>
    public async Task<Result> SendConfirmationAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var found = await FindSendableAsync(userId, cancellationToken);

        if (!found.IsSuccess)
        {
            return found;
        }

        var user = found.Value;

        if (user.EmailConfirmed)
        {
            return Result.Failure(UserErrors.EmailAlreadyConfirmed);
        }

        await SendAsync(user, UserTokenPurpose.EmailConfirmation, cancellationToken);

        return Result.Success();
    }

    /// <summary>Sends a password reset link for an admin, without the cooldown; for a user without a password it works as an invitation.</summary>
    public async Task<Result> SendPasswordResetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var found = await FindSendableAsync(userId, cancellationToken);

        if (!found.IsSuccess)
        {
            return found;
        }

        await SendAsync(found.Value, UserTokenPurpose.PasswordReset, cancellationToken);

        return Result.Success();
    }

    // An inactive user could not use the link, so none is issued.
    private async Task<Result<User>> FindSendableAsync(Guid userId, CancellationToken cancellationToken) =>
        await users.FindByIdAsync(userId, cancellationToken) switch
        {
            null => Result.Failure<User>(UserErrors.NotFound),
            { IsActive: false } => Result.Failure<User>(UserErrors.Inactive),
            _ when !Enabled => Result.Failure<User>(UserErrors.EmailDisabled),
            var user => Result.Success(user),
        };

    /// <summary>Issues the confirmation token of a new user, to be sent once the user is saved; null while email is off.</summary>
    internal AccountEmail? PrepareConfirmation(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return Enabled ? Issue(user, UserTokenPurpose.EmailConfirmation) : null;
    }

    internal async Task QueueAsync(AccountEmail email, CancellationToken cancellationToken)
    {
        if (await sender.SendAsync(email, cancellationToken))
        {
            logger.LogInformation("Queued the {Purpose} email for user {UserId}", email.Purpose, email.UserId);
        }
    }

    private async Task SendAsync(User user, UserTokenPurpose purpose, CancellationToken cancellationToken)
    {
        var email = Issue(user, purpose);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await QueueAsync(email, cancellationToken);
    }

    private async Task TrySendWithCooldownAsync(User user, UserTokenPurpose purpose, CancellationToken cancellationToken)
    {
        if (user.IssuedTokenWithin(purpose, timeProvider.GetUtcNow(), Cooldown))
        {
            logger.LogInformation("No {Purpose} email sent for user {UserId}, who was sent one within the cooldown", purpose, user.Id);

            return;
        }

        var email = Issue(user, purpose);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        // A concurrent request issued a token first, and its email is on the way.
        catch (Exception exception) when (exception is UniqueConstraintViolationException or ConcurrencyConflictException)
        {
            logger.LogInformation("No {Purpose} email sent for user {UserId}, since another request sent one", purpose, user.Id);

            return;
        }

        await QueueAsync(email, cancellationToken);
    }

    private AccountEmail Issue(User user, UserTokenPurpose purpose)
    {
        var token = tokenGenerator.Generate();
        var lifetime = purpose == UserTokenPurpose.EmailConfirmation ? options.ConfirmationTokenLifetime : options.PasswordResetTokenLifetime;
        user.IssueToken(purpose, token.Hash, timeProvider.GetUtcNow(), lifetime);

        // Captured here, on the request, since the email is written later on a background thread.
        return new AccountEmail(purpose, user.Id, user.Email, token.Token, CultureInfo.CurrentUICulture.Name);
    }

    private async Task<TokenHolder?> FindTokenHolderAsync(string? token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxTokenLength)
        {
            return null;
        }

        var hash = tokenGenerator.Hash(token.Trim());

        // An inactive user's link fails like any other, so the page reveals nothing about the account.
        return await users.FindByTokenHashAsync(hash, cancellationToken) is { IsActive: true } user ? new TokenHolder(user, hash) : null;
    }

    // A concurrent request that used the same token first wins; this one fails like a used link.
    // A concurrent failed sign-in changes the user's version too, and then the link keeps working, since this save consumed nothing.
    private async Task<bool> TrySaveConsumedAsync(CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return true;
        }
        catch (ConcurrencyConflictException)
        {
            return false;
        }
    }

    private sealed record TokenHolder(User User, string TokenHash);
}
