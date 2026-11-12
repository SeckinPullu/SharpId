namespace SharpId.Domain.UnitTests;

public sealed class EmailAddressTests
{
    [Theory]
    [InlineData(" Ada@Example.COM ", "ada@example.com")]
    [InlineData("İREM@example.com", "irem@example.com")]
    [InlineData("IŞIK@example.com", "işik@example.com")]
    [InlineData("ılık@example.com", "ılık@example.com")]
    [InlineData("Café@example.com", "café@example.com")]
    public void Normalize_trims_composes_and_lowercases_without_culture(string email, string expected) =>
        Assert.Equal(expected, EmailAddress.Normalize(email));

    [Fact]
    public void Normalize_ignores_the_current_culture()
    {
        var original = Thread.CurrentThread.CurrentCulture;

        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");

            Assert.Equal("info@example.com", EmailAddress.Normalize("INFO@example.com"));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = original;
        }
    }
}
