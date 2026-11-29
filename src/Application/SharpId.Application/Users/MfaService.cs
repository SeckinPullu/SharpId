using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Authorization;
using SharpId.Application.Common;
using SharpId.Application.Options;
using SharpId.Domain.Entities;

namespace SharpId.Application.Users;

/// <summary>Turns authenticator-based MFA on and off, checks its codes at sign-in and manages recovery codes.</summary>
public sealed class MfaService(
    IUserRepository users,
    IUnitOfWork unitOfWork,
    IPasswordHasher passwordHasher,
    ITotpService totp,
    IQrCodeRenderer qrCodes,
    BrandingOptions branding,
    LockoutOptions lockout,
    TimeProvider timeProvider,
    ILogger<MfaService> logger)
{
    private const int TotpDigits = 6;
    private const int SecretGroupLength = 4;

    private readonly UserWrites _writes = new(users, unitOfWork, lockout, logger);

    public async Task<Result<MfaStatus>> GetStatusAsync(UserSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        return await FindSessionUserAsync(session, cancellationToken) is { } user
            ? Result.Success(new MfaStatus(user.MfaEnabled, user.RecoveryCodes.Count))
            : Result.Failure<MfaStatus>(MfaErrors.SignInAgain);
    }

    /// <summary>Describes a secret to set up, a new one unless the caller carries the one it issued before.</summary>
    public async Task<Result<MfaEnrollment>> BeginEnrollmentAsync(
        UserSession session, string? secret = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (await FindSessionUserAsync(session, cancellationToken) is not { } user)
        {
            return Result.Failure<MfaEnrollment>(MfaErrors.SignInAgain);
        }

        if (user.MfaEnabled)
        {
            return Result.Failure<MfaEnrollment>(MfaErrors.AlreadyEnabled);
        }

        secret ??= totp.GenerateSecret();
        var uri = totp.CreateUri(branding.Name, user.Email, secret);

        return Result.Success(new MfaEnrollment(secret, Group(secret), qrCodes.RenderSvg(uri)));
    }

    /// <summary>Turns MFA on once the code matches the secret, which is stored only now.</summary>
    public async Task<Result<MfaEnabled>> EnableAsync(
        UserSession session, string? secret, string? code, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrEmpty(secret);

        if (await FindSessionUserAsync(session, cancellationToken) is not { } user)
        {
            return Result.Failure<MfaEnabled>(MfaErrors.SignInAgain);
        }

        if (user.MfaEnabled)
        {
            return Result.Failure<MfaEnabled>(MfaErrors.AlreadyEnabled);
        }

        // The secret belongs to no account yet, so a wrong code here guesses nothing and is not counted.
        if (ExtractTotpDigits(code) is not { } digits || totp.Verify(secret, digits, timeProvider.GetUtcNow(), lastAcceptedStep: null) is not { } step)
        {
            return Result.Failure<MfaEnabled>(MfaErrors.InvalidCode);
        }

        var generated = RecoveryCodes.Generate();
        user.EnableMfa(secret, generated.Hashes, step);

        if (!await TrySaveOnceAsync(cancellationToken))
        {
            return Result.Failure<MfaEnabled>(MfaErrors.Conflict);
        }

        logger.LogInformation("MFA enabled for user {UserId}", user.Id);

        return Result.Success(new MfaEnabled(generated.Codes, user.SecurityStamp));
    }

    /// <summary>Turns MFA off after the password and a code, which a recovery code may be.</summary>
    public async Task<Result<MfaDisabled>> DisableAsync(
        UserSession session, string? password, string? code, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        var verified = await AuthorizeChangeAsync(session, password, code, cancellationToken);

        if (!verified.IsSuccess)
        {
            return Result.Failure<MfaDisabled>(verified.Errors);
        }

        var (user, proof) = verified.Value;

        // The code is spent in the same save as the change, so a conflict leaves both as they were.
        if (!Spend(user, proof))
        {
            return Result.Failure<MfaDisabled>(MfaErrors.InvalidCode);
        }

        user.DisableMfa();
        user.ClearAccessFailures();

        if (!await TrySaveOnceAsync(cancellationToken))
        {
            return Result.Failure<MfaDisabled>(MfaErrors.Conflict);
        }

        logger.LogInformation("MFA disabled for user {UserId}", user.Id);

        return Result.Success(new MfaDisabled(user.SecurityStamp));
    }

    /// <summary>Replaces every recovery code after the password and a code, which a recovery code may be.</summary>
    public async Task<Result<RecoveryCodeSet>> RegenerateRecoveryCodesAsync(
        UserSession session, string? password, string? code, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        var verified = await AuthorizeChangeAsync(session, password, code, cancellationToken);

        if (!verified.IsSuccess)
        {
            return Result.Failure<RecoveryCodeSet>(verified.Errors);
        }

        var (user, proof) = verified.Value;
        var generated = RecoveryCodes.Generate();

        if (!Spend(user, proof))
        {
            return Result.Failure<RecoveryCodeSet>(MfaErrors.InvalidCode);
        }

        user.ReplaceRecoveryCodes(generated.Hashes);
        user.ClearAccessFailures();

        if (!await TrySaveOnceAsync(cancellationToken))
        {
            return Result.Failure<RecoveryCodeSet>(MfaErrors.Conflict);
        }

        logger.LogInformation("Recovery codes regenerated for user {UserId}", user.Id);

        return Result.Success(new RecoveryCodeSet(generated.Codes));
    }

    /// <summary>Checks the code of a user who gave the right password, which is 6 digits for the authenticator or anything else for a recovery code.</summary>
    public async Task<Result<MfaSignIn>> VerifyChallengeAsync(
        Guid userId, string securityStamp, string? input, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(securityStamp);

        var user = await users.FindWithRecoveryCodesAsync(userId, cancellationToken);

        if (user is not { IsActive: true, MfaEnabled: true } || user.SecurityStamp != securityStamp)
        {
            logger.LogInformation("MFA challenge of user {UserId} no longer applies", userId);

            return Result.Failure<MfaSignIn>(MfaErrors.SignInAgain);
        }

        var now = timeProvider.GetUtcNow();

        if (user.IsLockedOut(now))
        {
            logger.LogInformation("MFA challenge attempt for user {UserId} during a lockout", user.Id);

            return Result.Failure<MfaSignIn>(MfaErrors.TooManyAttempts);
        }

        if (Prove(user, input, now) is not { } proof)
        {
            logger.LogInformation("Wrong MFA code for user {UserId}", user.Id);
            await _writes.RecordFailureAsync(user, now, cancellationToken);

            return Result.Failure<MfaSignIn>(MfaErrors.InvalidCode);
        }

        var outcome = proof.Step is { } step
            ? await AcceptStepAsync(user, securityStamp, step, now, cancellationToken)
            : await SpendRecoveryCodeAsync(user, proof, cancellationToken);

        switch (outcome)
        {
            case Outcome.Accepted:
                // The session carries the stamp the challenge began with, which a reread has just confirmed.
                if (proof.Step is null)
                {
                    logger.LogInformation("Recovery code used by user {UserId}, {Count} left", user.Id, user.RecoveryCodes.Count);
                }
                else
                {
                    logger.LogInformation("MFA challenge passed by user {UserId}", user.Id);
                }

                return Result.Success(new MfaSignIn(
                    user.Id,
                    securityStamp,
                    proof.Step is null ? AuthenticationMethods.PasswordAndRecoveryCode : AuthenticationMethods.PasswordAndAuthenticator));

            case Outcome.Locked:
                logger.LogInformation("MFA challenge attempt for user {UserId} during a lockout", user.Id);

                return Result.Failure<MfaSignIn>(MfaErrors.TooManyAttempts);

            case Outcome.Ended:
                logger.LogInformation("MFA challenge of user {UserId} no longer applies", user.Id);

                return Result.Failure<MfaSignIn>(MfaErrors.SignInAgain);

            default:
                logger.LogInformation("MFA code of user {UserId} was used by a concurrent request first", user.Id);

                return Result.Failure<MfaSignIn>(MfaErrors.InvalidCode);
        }
    }

    /// <summary>The user behind the form and the code they proved, after the lockout, password and code checks, or why the form fails.</summary>
    private async Task<Result<(User User, CodeProof Proof)>> AuthorizeChangeAsync(
        UserSession session, string? password, string? code, CancellationToken cancellationToken)
    {
        if (await FindSessionUserAsync(session, cancellationToken) is not { } user)
        {
            return Result.Failure<(User, CodeProof)>(MfaErrors.SignInAgain);
        }

        if (!user.MfaEnabled)
        {
            return Result.Failure<(User, CodeProof)>(MfaErrors.NotEnabled);
        }

        var now = timeProvider.GetUtcNow();

        if (user.IsLockedOut(now))
        {
            logger.LogInformation("Security form attempt for user {UserId} during a lockout", user.Id);

            return Result.Failure<(User, CodeProof)>(MfaErrors.TooManyAttempts);
        }

        if (user.PasswordHash is null || string.IsNullOrEmpty(password) || passwordHasher.Verify(user.PasswordHash, password) == PasswordVerification.Failed)
        {
            logger.LogInformation("Wrong password on a security form for user {UserId}", user.Id);
            await _writes.RecordFailureAsync(user, now, cancellationToken);

            return Result.Failure<(User, CodeProof)>(MfaErrors.InvalidPassword);
        }

        if (Prove(user, code, now) is not { } proof)
        {
            logger.LogInformation("Wrong MFA code on a security form for user {UserId}", user.Id);
            await _writes.RecordFailureAsync(user, now, cancellationToken);

            return Result.Failure<(User, CodeProof)>(MfaErrors.InvalidCode);
        }

        return Result.Success((user, proof));
    }

    /// <summary>Checks a code without spending it: an authenticator code against the secret and the last step, a recovery code against the loaded ones.</summary>
    private CodeProof? Prove(User user, string? input, DateTimeOffset now)
    {
        if (ExtractTotpDigits(input) is { } digits)
        {
            return totp.Verify(user.TotpSecret!, digits, now, user.LastTotpStep) is { } step ? new CodeProof(step, null) : null;
        }

        return RecoveryCodes.Normalize(input) is { } canonical && RecoveryCodes.Hash(canonical) is var hash
            && user.RecoveryCodes.Any(code => code.CodeHash == hash)
                ? new CodeProof(null, hash)
                : null;
    }

    // The caller saves it together with the change the code allows.
    private static bool Spend(User user, CodeProof proof) =>
        proof.Step is { } step ? user.AcceptTotpStep(step) : user.ConsumeRecoveryCode(proof.RecoveryHash!);

    /// <summary>Saves the step on the user, which only changes the user's row, so a conflict is read again and decided on the new state.</summary>
    private async Task<Outcome> AcceptStepAsync(
        User user, string securityStamp, long step, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var secret = user.TotpSecret;
        var outcome = Outcome.Lost;

        var saved = await _writes.SaveWithRetryAsync(
            user,
            current =>
            {
                // The reread decides again: a changed stamp or MFA ends the challenge, a lockout stops it, and a use of this step elsewhere voids the code.
                if (current.SecurityStamp != securityStamp || !current.IsActive || current.TotpSecret != secret)
                {
                    outcome = Outcome.Ended;

                    return false;
                }

                if (current.IsLockedOut(now))
                {
                    outcome = Outcome.Locked;

                    return false;
                }

                if (!current.AcceptTotpStep(step))
                {
                    outcome = Outcome.Lost;

                    return false;
                }

                outcome = Outcome.Accepted;
                current.ClearAccessFailures();

                return true;
            },
            UserWrites.SuccessRetries,
            cancellationToken);

        return saved ? outcome : Outcome.Lost;
    }

    /// <summary>Deletes the code's row together with counted failures, in one save that is not tried again: a conflict means the row is gone or nothing can be trusted.</summary>
    private async Task<Outcome> SpendRecoveryCodeAsync(User user, CodeProof proof, CancellationToken cancellationToken)
    {
        if (!Spend(user, proof))
        {
            return Outcome.Lost;
        }

        // Clears nothing, and leaves the user's row alone, in the usual case of no counted failures.
        user.ClearAccessFailures();

        return await TrySaveOnceAsync(cancellationToken) ? Outcome.Accepted : Outcome.Lost;
    }

    // A change to recovery codes or the secret is saved once: after a conflict the tracked codes no longer match the database, so nothing is spent and the user tries again.
    private async Task<bool> TrySaveOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return true;
        }
        catch (ConcurrencyConflictException)
        {
            // The tracked user holds the change that was not saved, which the answer's page must not read as the user's state.
            unitOfWork.DiscardChanges();

            return false;
        }
    }

    // A session that no longer matches the stamp ended when MFA or the password changed, and must not change MFA again.
    private async Task<User?> FindSessionUserAsync(UserSession session, CancellationToken cancellationToken) =>
        await users.FindWithRecoveryCodesAsync(session.UserId, cancellationToken) is { } user && Unusable(user, session) is null ? user : null;

    private static Error? Unusable(User user, UserSession session) =>
        user.IsActive && user.SecurityStamp == session.SecurityStamp ? null : MfaErrors.SignInAgain;

    private static string? ExtractTotpDigits(string? input)
    {
        var digits = new string([.. (input ?? string.Empty).Where(character => !char.IsWhiteSpace(character))]);

        return digits.Length == TotpDigits && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    private static string Group(string secret) =>
        string.Join(' ', Enumerable.Range(0, (secret.Length + SecretGroupLength - 1) / SecretGroupLength)
            .Select(group => secret.Substring(group * SecretGroupLength, Math.Min(SecretGroupLength, secret.Length - group * SecretGroupLength))));

    /// <summary>A code that checked out, as the step to accept or the hash of the recovery code to spend.</summary>
    private sealed record CodeProof(long? Step, string? RecoveryHash);

    private enum Outcome
    {
        Accepted,

        /// <summary>The code was valid, but a concurrent request spent it first, which counts for nothing.</summary>
        Lost,

        /// <summary>A lockout began since the challenge was read.</summary>
        Locked,

        /// <summary>The stamp, the secret or the user changed since the challenge began.</summary>
        Ended,
    }
}
