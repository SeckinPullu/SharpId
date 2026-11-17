using SharpId.Domain.Entities;

namespace SharpId.Domain.UnitTests;

public sealed class RoleTests
{
    [Fact]
    public void Create_keeps_the_name_and_a_trimmed_description()
    {
        var role = Role.Create("admin", "  Manages everything ");

        Assert.Equal("admin", role.Name);
        Assert.Equal("Manages everything", role.Description);
        Assert.Equal(7, role.Id.Version);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Create_rejects_a_blank_name(string name) =>
        Assert.ThrowsAny<ArgumentException>(() => Role.Create(name, description: null));

    [Fact]
    public void A_blank_description_is_stored_as_null()
    {
        var role = Role.Create("admin", "Admins");

        role.ChangeDescription("  ");

        Assert.Null(role.Description);
    }
}
