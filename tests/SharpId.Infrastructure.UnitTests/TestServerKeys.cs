using SharpId.Domain.Entities;
using SharpId.Infrastructure.OpenIdConnect;

namespace SharpId.Infrastructure.UnitTests;

/// <summary>Builds server keys with a creation time, which the database interceptor sets in production.</summary>
internal static class TestServerKeys
{
    public static ServerKey Created(ServerKeyPurpose purpose, int generation, DateTimeOffset createdAt)
    {
        var key = ServerKeyMaterial.Generate(purpose, generation);
        typeof(ServerKey).GetProperty(nameof(ServerKey.CreatedAt))!.SetValue(key, createdAt);

        return key;
    }

    /// <summary>A fresh signing and encryption key, as the first start creates them.</summary>
    public static List<ServerKey> Fresh(DateTimeOffset now) =>
        [Created(ServerKeyPurpose.Signing, 1, now), Created(ServerKeyPurpose.Encryption, 1, now)];
}

/// <summary>A clock the test moves by hand.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
