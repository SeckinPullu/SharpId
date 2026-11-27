using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Infrastructure.Security;

/// <summary>32 random bytes in base64url, stored as an unkeyed SHA-256 hash.</summary>
internal sealed class UserTokenGenerator : IUserTokenGenerator
{
    private const int TokenBytes = 32;

    public GeneratedUserToken Generate()
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

        return new GeneratedUserToken(token, Hash(token));
    }

    // 256 random bits cannot be guessed from their hash, so no key is needed and the hash survives secret rotation.
    // Lenient UTF-8, since a mangled token from a link should fail to match rather than throw.
    public string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);

        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}
