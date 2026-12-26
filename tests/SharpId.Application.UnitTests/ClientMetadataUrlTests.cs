using SharpId.Application.ClientMetadata;

namespace SharpId.Application.UnitTests;

public sealed class ClientMetadataUrlTests
{
    private const string Prefix = "https://client.example.com/";

    [Theory]
    [InlineData("https://client.example.com/oauth/client-metadata")]
    [InlineData("https://client.example.com/a")]
    [InlineData("https://client.example.com/a/")]
    [InlineData("https://client.example.com:8443/a")]
    [InlineData("https://client.example.com/Case/Matters.json")]
    [InlineData("https://client.example.com/a%20b/@me;v=1")]
    [InlineData("https://claude.ai/oauth/claude-code-client-metadata")]
    [InlineData("https://claude.ai/oauth/mcp-oauth-client-metadata")]
    public void Canonical_urls_are_accepted_as_they_are(string clientId)
    {
        Assert.True(ClientMetadataUrl.TryParse(clientId, out var url));
        Assert.Equal(clientId, url.AbsoluteUri);
    }

    [Theory]
    [InlineData("https://client.example.com")] // no path
    [InlineData("https://client.example.com/")]
    [InlineData("https://client.example.com/a?")]
    [InlineData("https://client.example.com/a?b=c")]
    [InlineData("https://client.example.com?b=/c")]
    [InlineData("https://client.example.com/a#")]
    [InlineData("https://client.example.com/a#b")]
    [InlineData("https://user@client.example.com/a")]
    [InlineData("https://user:secret@client.example.com/a")]
    [InlineData("https://@client.example.com/a")]
    [InlineData("https://client.example.com@evil.example/a")]
    [InlineData("https://client.example.com/a/../b")]
    [InlineData("https://client.example.com/a/./b")]
    [InlineData("https://client.example.com/a/..")]
    [InlineData("https://client.example.com/a/%2e%2e/b")]
    [InlineData("https://client.example.com/a/%2E/b")]
    [InlineData("https://CLIENT.example.com/a")]
    [InlineData("https://client.example.com:443/a")]
    [InlineData("https://client.example.com:08443/a")]
    [InlineData("https://client.example.com/%41")]
    [InlineData("https://client.example.com\\a")]
    [InlineData("https://client.example.com/a\\b")]
    [InlineData("https://client.example.com/a b")]
    [InlineData("https://client.example.com/a\n")]
    [InlineData("https://client.example.com/a\r\nINFO forged")]
    [InlineData("https://client.example.com/é")]
    [InlineData("https://bücher.example/a")]
    [InlineData("https://127.1/a")]
    [InlineData("https://")]
    [InlineData("https:///a")]
    public void Other_urls_are_refused_rather_than_normalized(string clientId)
    {
        Assert.True(ClientMetadataUrl.IsMetadataUrl(clientId));
        Assert.False(ClientMetadataUrl.TryParse(clientId, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("web")]
    [InlineData("http://client.example.com/a")]
    [InlineData("HTTPS://client.example.com/a")]
    [InlineData(" https://client.example.com/a")]
    public void Other_client_ids_are_not_metadata_urls(string? clientId)
    {
        Assert.False(ClientMetadataUrl.IsMetadataUrl(clientId));
        Assert.False(ClientMetadataUrl.TryParse(clientId, out _));
    }

    [Fact]
    public void A_url_is_at_most_as_long_as_the_client_id_column()
    {
        var longest = Prefix + new string('a', ClientMetadataUrl.MaxLength - Prefix.Length);

        Assert.True(ClientMetadataUrl.TryParse(longest, out _));
        Assert.False(ClientMetadataUrl.TryParse(longest + "a", out _));
    }
}
