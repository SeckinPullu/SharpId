namespace SharpId.Domain.Entities;

/// <summary>A key the OpenID Connect server signs or encrypts tokens with.</summary>
public sealed class ServerKey : ITimestamped
{
    public const int MaxAlgorithmLength = 32;

    private ServerKey()
    {
    }

    private ServerKey(ServerKeyPurpose purpose, int generation, string algorithm, string material)
    {
        Id = Guid.CreateVersion7();
        Purpose = purpose;
        Generation = generation;
        Algorithm = algorithm;
        Material = material;
    }

    public Guid Id { get; private set; }

    public ServerKeyPurpose Purpose { get; private set; }

    /// <summary>Counts keys per purpose; replicas creating the same generation collide on a unique constraint.</summary>
    public int Generation { get; private set; }

    public string Algorithm { get; private set; } = string.Empty;

    /// <summary>The private or secret key, never logged or returned outside the server.</summary>
    public string Material { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static ServerKey Create(ServerKeyPurpose purpose, int generation, string algorithm, string material)
    {
        if (!Enum.IsDefined(purpose))
        {
            throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unknown key purpose.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(generation, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(algorithm);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(algorithm.Length, MaxAlgorithmLength, nameof(algorithm));
        ArgumentException.ThrowIfNullOrWhiteSpace(material);

        return new ServerKey(purpose, generation, algorithm, material);
    }
}

public enum ServerKeyPurpose
{
    Signing = 1,
    Encryption = 2,
}
