namespace SharpId.Application.Abstractions.Security;

/// <summary>Creates authenticator secrets and checks the time-based codes made from them (RFC 6238).</summary>
public interface ITotpService
{
    /// <summary>A new random secret in unpadded base32.</summary>
    string GenerateSecret();

    /// <summary>The time step the code matches, one step either way, or null when it matches none or only a step not later than <paramref name="lastAcceptedStep"/>.</summary>
    long? Verify(string secret, string code, DateTimeOffset now, long? lastAcceptedStep);

    /// <summary>The <c>otpauth://</c> link authenticator apps read from a QR code.</summary>
    string CreateUri(string issuer, string accountName, string secret);
}
