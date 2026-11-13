using SharpId.Domain.Entities;

namespace SharpId.Domain.UnitTests;

public sealed class DataProtectionKeyTests
{
    [Fact]
    public void Create_keeps_the_name_and_xml_with_a_time_ordered_id()
    {
        var key = DataProtectionKey.Create("key-1", "<key />");

        Assert.Equal("key-1", key.FriendlyName);
        Assert.Equal("<key />", key.Xml);
        Assert.Equal(7, key.Id.Version);
    }

    [Theory]
    [InlineData("", "<key />")]
    [InlineData("key-1", " ")]
    public void Create_rejects_empty_values(string friendlyName, string xml) =>
        Assert.ThrowsAny<ArgumentException>(() => DataProtectionKey.Create(friendlyName, xml));

    [Fact]
    public void Create_rejects_a_name_longer_than_the_limit() =>
        Assert.ThrowsAny<ArgumentException>(
            () => DataProtectionKey.Create(new string('k', DataProtectionKey.MaxFriendlyNameLength + 1), "<key />"));
}
