using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Common;

namespace SharpId.Infrastructure.Security;

/// <summary>RFC 6238 with HMAC-SHA1, 6 digits and 30-second steps, as every authenticator app reads it.</summary>
internal sealed class TotpService : ITotpService
{
    public const int StepSeconds = 30;

    private const int SecretBytes = 20;
    private const int Digits = 6;
    private const int Modulus = 1_000_000;
    private const int ToleratedSteps = 1;

    public string GenerateSecret() => Base32.Encode(RandomNumberGenerator.GetBytes(SecretBytes));

    public long? Verify(string secret, string code, DateTimeOffset now, long? lastAcceptedStep)
    {
        ArgumentNullException.ThrowIfNull(secret);
        ArgumentNullException.ThrowIfNull(code);

        if (code.Length != Digits || !code.All(char.IsAsciiDigit) || !Base32.TryDecode(secret, out var key))
        {
            return null;
        }

        var current = StepAt(now);
        var submitted = Encoding.ASCII.GetBytes(code);
        long? accepted = null;

        for (var step = current - ToleratedSteps; step <= current + ToleratedSteps; step++)
        {
            // Every step is compared, so the time taken does not say which one matched.
            var matches = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(key, step)), submitted);

            if (matches && step > (lastAcceptedStep ?? long.MinValue))
            {
                accepted ??= step;
            }
        }

        return accepted;
    }

    public string CreateUri(string issuer, string accountName, string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountName);
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);

        var escapedIssuer = Uri.EscapeDataString(issuer);

        return $"otpauth://totp/{escapedIssuer}:{Uri.EscapeDataString(accountName)}"
            + $"?secret={secret}&issuer={escapedIssuer}&algorithm=SHA1&digits={Digits}&period={StepSeconds}";
    }

    public static long StepAt(DateTimeOffset time) => time.ToUnixTimeSeconds() / StepSeconds;

    /// <summary>The code of one time step: HOTP (RFC 4226) with the step as the counter.</summary>
    public static string Code(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);

        var hash = HMACSHA1.HashData(key, counter);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];

        return (binary % Modulus).ToString("D" + Digits, CultureInfo.InvariantCulture);
    }
}
