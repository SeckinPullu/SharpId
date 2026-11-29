using System.Security.Cryptography;

namespace SharpId.Domain.Entities;

/// <summary>A person who signs in through SharpId.</summary>
public sealed class User : ITimestamped
{
    public const int SecurityStampMaxLength = 64;

    private readonly List<Role> _roles = [];
    private readonly List<UserToken> _tokens = [];
    private readonly List<UserRecoveryCode> _recoveryCodes = [];

    private User()
    {
    }

    private User(string email, string? passwordHash)
    {
        Id = Guid.CreateVersion7();
        Email = email;
        PasswordHash = passwordHash;
        IsActive = true;
        SecurityStamp = NewSecurityStamp();
        Version = Guid.NewGuid();
    }

    public Guid Id { get; private set; }

    public string Email { get; private set; } = string.Empty;

    public bool EmailConfirmed { get; private set; }

    /// <summary>Null for a user created without a password, who cannot sign in until one is set.</summary>
    public string? PasswordHash { get; private set; }

    public string? FirstName { get; private set; }

    public string? LastName { get; private set; }

    public string? PhoneNumber { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>Sessions carry it and end once it changes, which setting a password and turning MFA on or off do.</summary>
    public string SecurityStamp { get; private set; } = string.Empty;

    /// <summary>Wrong passwords counted since <see cref="LastFailedAt"/> fell outside the failure window or a lockout ended.</summary>
    public int AccessFailedCount { get; private set; }

    public DateTimeOffset? LastFailedAt { get; private set; }

    /// <summary>Sign-in is refused until then, and a past value means the lockout has ended.</summary>
    public DateTimeOffset? LockoutEnd { get; private set; }

    /// <summary>The authenticator's base32 secret, or null while MFA is off.</summary>
    public string? TotpSecret { get; private set; }

    /// <summary>The time step of the last accepted authenticator code; a code for that step or an earlier one is a replay.</summary>
    public long? LastTotpStep { get; private set; }

    /// <summary>Changes on every save that updates the user, so a write based on an outdated read fails.</summary>
    public Guid Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<Role> Roles => _roles;

    /// <summary>At most one token per purpose.</summary>
    public IReadOnlyCollection<UserToken> Tokens => _tokens;

    /// <summary>The roles in the order tokens and the Admin API list them.</summary>
    public IEnumerable<Role> RolesByName() => _roles.OrderBy(role => role.Name, StringComparer.Ordinal);

    public bool HasPassword => PasswordHash is not null;

    public bool MfaEnabled => TotpSecret is not null;

    /// <summary>The unused recovery codes, which exist only while MFA is on; they are loaded only where a repository says so, and every method that changes them needs them loaded.</summary>
    public IReadOnlyCollection<UserRecoveryCode> RecoveryCodes => _recoveryCodes;

    /// <summary>A user who registered themselves, which always takes a password.</summary>
    public static User Register(string email, string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        return Create(email, passwordHash);
    }

    /// <summary>A user created for someone, with or without a password.</summary>
    public static User Create(string email, string? passwordHash)
    {
        if (passwordHash is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        }

        return new User(RequireEmail(email), passwordHash);
    }

    public void UpdateProfile(string? firstName, string? lastName, string? phoneNumber)
    {
        FirstName = Text.OrNull(firstName);
        LastName = Text.OrNull(lastName);
        PhoneNumber = Text.OrNull(phoneNumber);
    }

    /// <summary>A different address must be confirmed again and voids every link sent to the old one; a change of case keeps both.</summary>
    public void ChangeEmail(string email)
    {
        var changed = RequireEmail(email);

        if (EmailAddress.Normalize(changed) != EmailAddress.Normalize(Email))
        {
            EmailConfirmed = false;

            // The old inbox may no longer belong to the user, so its links must neither confirm nor reset anything.
            _tokens.Clear();
        }

        Email = changed;
    }

    public void ConfirmEmail() => EmailConfirmed = true;

    /// <summary>Sets a new password, which ends the user's sessions, voids an outstanding reset link and lifts a lockout.</summary>
    public void SetPassword(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        PasswordHash = passwordHash;
        RenewSecurityStamp();
        DropToken(UserTokenPurpose.PasswordReset);
        ClearAccessFailures();
    }

    /// <summary>Stores a stronger hash of the same password, so sessions stay.</summary>
    public void UpgradePasswordHash(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        PasswordHash = passwordHash;
    }

    public bool IsLockedOut(DateTimeOffset now) => LockoutEnd > now;

    /// <summary>The end of a lockout still in force at <paramref name="now"/>, or null.</summary>
    public DateTimeOffset? LockedUntil(DateTimeOffset now) => IsLockedOut(now) ? LockoutEnd : null;

    /// <summary>Counts a wrong password and returns true when it is the one that locks the user.</summary>
    public bool RecordFailedSignIn(DateTimeOffset now, LockoutPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        // Sign-in never checks a password during a lockout, so nothing is counted then.
        if (IsLockedOut(now))
        {
            return false;
        }

        // The window slides from the last failure, and an ended lockout leaves a fresh count.
        if (LockoutEnd is not null || LastFailedAt is not { } last || now - last > policy.FailureWindow)
        {
            AccessFailedCount = 0;
            LockoutEnd = null;
        }

        AccessFailedCount++;
        LastFailedAt = now;

        if (AccessFailedCount < policy.MaxFailedAttempts)
        {
            return false;
        }

        LockoutEnd = now + policy.Duration;

        return true;
    }

    /// <summary>Forgets counted failures and lifts a lockout, returning false when there was nothing to clear.</summary>
    public bool ClearAccessFailures()
    {
        if (AccessFailedCount == 0 && LastFailedAt is null && LockoutEnd is null)
        {
            return false;
        }

        AccessFailedCount = 0;
        LastFailedAt = null;
        LockoutEnd = null;

        return true;
    }

    /// <summary>Lifts a lockout for an admin, so the user has every attempt again.</summary>
    public void Unlock() => ClearAccessFailures();

    /// <summary>Turns MFA on after a valid code for <paramref name="acceptedStep"/> and ends the user's other sessions; false when it is on already.</summary>
    public bool EnableMfa(string totpSecret, IEnumerable<string> recoveryCodeHashes, long acceptedStep)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(totpSecret);
        ArgumentNullException.ThrowIfNull(recoveryCodeHashes);

        if (MfaEnabled)
        {
            return false;
        }

        TotpSecret = totpSecret;
        LastTotpStep = acceptedStep;
        RenewSecurityStamp();
        ReplaceRecoveryCodes(recoveryCodeHashes);

        return true;
    }

    /// <summary>Turns MFA off and ends the user's other sessions.</summary>
    public void DisableMfa()
    {
        if (!MfaEnabled)
        {
            throw new InvalidOperationException("MFA is off.");
        }

        ResetMfa();
    }

    /// <summary>Removes the secret and the recovery codes, renewing the stamp only when MFA was on; returns whether it was.</summary>
    public bool ResetMfa()
    {
        if (!MfaEnabled)
        {
            return false;
        }

        TotpSecret = null;
        LastTotpStep = null;
        _recoveryCodes.Clear();
        RenewSecurityStamp();

        return true;
    }

    /// <summary>Replaces every recovery code, keeping the ones already in the set so that applying it again after a failed save leaves one set only.</summary>
    public void ReplaceRecoveryCodes(IEnumerable<string> codeHashes)
    {
        ArgumentNullException.ThrowIfNull(codeHashes);

        if (!MfaEnabled)
        {
            throw new InvalidOperationException("Recovery codes exist only while MFA is on.");
        }

        var hashes = codeHashes.ToHashSet(StringComparer.Ordinal);
        ArgumentOutOfRangeException.ThrowIfZero(hashes.Count, nameof(codeHashes));

        _recoveryCodes.RemoveAll(code => !hashes.Contains(code.CodeHash));

        foreach (var hash in hashes.Where(hash => _recoveryCodes.All(code => code.CodeHash != hash)))
        {
            _recoveryCodes.Add(new UserRecoveryCode(hash));
        }
    }

    /// <summary>Accepts the step of a valid code unless it is not later than the last one used, which makes it a replay.</summary>
    public bool AcceptTotpStep(long step)
    {
        if (!MfaEnabled || step <= LastTotpStep)
        {
            return false;
        }

        LastTotpStep = step;

        return true;
    }

    /// <summary>Removes the recovery code with this hash, which leaves the user itself unchanged; false when there is none.</summary>
    public bool ConsumeRecoveryCode(string codeHash)
    {
        ArgumentNullException.ThrowIfNull(codeHash);

        return _recoveryCodes.RemoveAll(code => code.CodeHash == codeHash) > 0;
    }

    public void Activate() => IsActive = true;

    /// <summary>Stops the user from signing in and voids every link sent to them.</summary>
    public void Deactivate()
    {
        IsActive = false;
        _tokens.Clear();
    }

    /// <summary>Issues a token for the purpose, replacing the one issued before.</summary>
    public void IssueToken(UserTokenPurpose purpose, string tokenHash, DateTimeOffset now, TimeSpan lifetime)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);

        if (TokenFor(purpose) is { } existing)
        {
            existing.Replace(tokenHash, now, now + lifetime);

            return;
        }

        _tokens.Add(new UserToken(purpose, tokenHash, now, now + lifetime));
    }

    /// <summary>True when a token for the purpose was issued less than <paramref name="cooldown"/> ago.</summary>
    public bool IssuedTokenWithin(UserTokenPurpose purpose, DateTimeOffset now, TimeSpan cooldown) =>
        TokenFor(purpose) is { } token && now - token.CreatedAt < cooldown;

    /// <summary>Removes the token when it matches the purpose and has not expired; false otherwise.</summary>
    public bool ConsumeToken(UserTokenPurpose purpose, string tokenHash, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tokenHash);

        if (TokenFor(purpose) is not { } token || token.TokenHash != tokenHash || token.IsExpired(now))
        {
            return false;
        }

        _tokens.Remove(token);

        return true;
    }

    /// <summary>False when the user already has the role.</summary>
    public bool AssignRole(Role role)
    {
        ArgumentNullException.ThrowIfNull(role);

        if (_roles.Any(held => held.Id == role.Id))
        {
            return false;
        }

        _roles.Add(role);

        return true;
    }

    /// <summary>False when the user does not have the role.</summary>
    public bool RemoveRole(Role role)
    {
        ArgumentNullException.ThrowIfNull(role);

        return _roles.RemoveAll(held => held.Id == role.Id) > 0;
    }

    private UserToken? TokenFor(UserTokenPurpose purpose) => _tokens.SingleOrDefault(token => token.Purpose == purpose);

    private void DropToken(UserTokenPurpose purpose) => _tokens.RemoveAll(token => token.Purpose == purpose);

    private void RenewSecurityStamp() => SecurityStamp = NewSecurityStamp();

    private static string NewSecurityStamp() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>The trimmed address, after checking it fits the column and has an '@'.</summary>
    private static string RequireEmail(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);

        var trimmed = email.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, EmailAddress.MaxLength, nameof(email));

        if (!trimmed.Contains('@', StringComparison.Ordinal))
        {
            throw new ArgumentException("An email address needs an '@'.", nameof(email));
        }

        return trimmed;
    }
}
