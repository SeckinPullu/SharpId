using SharpId.Domain.Entities;

namespace SharpId.Domain.UnitTests;

public sealed class ServerKeyTests
{
    [Fact]
    public void Create_keeps_the_values_with_a_time_ordered_id()
    {
        var key = ServerKey.Create(ServerKeyPurpose.Signing, 1, "RS256", "material");

        Assert.Equal(ServerKeyPurpose.Signing, key.Purpose);
        Assert.Equal(1, key.Generation);
        Assert.Equal("RS256", key.Algorithm);
        Assert.Equal("material", key.Material);
        Assert.Equal(7, key.Id.Version);
    }

    [Theory]
    [InlineData(0, "RS256", "material")]
    [InlineData(1, "", "material")]
    [InlineData(1, "RS256", " ")]
    public void Create_rejects_invalid_values(int generation, string algorithm, string material) =>
        Assert.ThrowsAny<ArgumentException>(() => ServerKey.Create(ServerKeyPurpose.Encryption, generation, algorithm, material));

    [Fact]
    public void Create_rejects_an_unknown_purpose() =>
        Assert.ThrowsAny<ArgumentException>(() => ServerKey.Create((ServerKeyPurpose)99, 1, "RS256", "material"));

    [Fact]
    public void Create_rejects_an_algorithm_longer_than_the_limit() =>
        Assert.ThrowsAny<ArgumentException>(
            () => ServerKey.Create(ServerKeyPurpose.Signing, 1, new string('A', ServerKey.MaxAlgorithmLength + 1), "material"));
}
