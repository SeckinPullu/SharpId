using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.Security;

/// <summary>Microsoft's Identity V3 hasher: PBKDF2 with HMAC-SHA512 and the configured iteration count.</summary>
internal sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    private readonly PasswordHasher<Pbkdf2PasswordHasher> _hasher;
    private readonly Lazy<string> _dummyHash;

    public Pbkdf2PasswordHasher(IOptions<PasswordHashingOptions> options)
    {
        _hasher = new PasswordHasher<Pbkdf2PasswordHasher>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
            IterationCount = options.Value.Iterations,
        }));
        _dummyHash = new Lazy<string>(() => Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))));
    }

    public string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        return _hasher.HashPassword(this, password);
    }

    public PasswordVerification Verify(string hash, string password)
    {
        ArgumentNullException.ThrowIfNull(hash);
        ArgumentNullException.ThrowIfNull(password);

        return _hasher.VerifyHashedPassword(this, hash, password) switch
        {
            PasswordVerificationResult.Success => PasswordVerification.Success,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordVerification.SuccessRehashNeeded,
            _ => PasswordVerification.Failed,
        };
    }

    public void SimulateVerification(string password) => Verify(_dummyHash.Value, password);
}
