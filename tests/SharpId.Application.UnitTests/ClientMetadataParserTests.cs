using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SharpId.Application.ClientMetadata;

namespace SharpId.Application.UnitTests;

public sealed class ClientMetadataParserTests
{
    private const string ClientId = "https://client.example.com/oauth/client-metadata";

    [Fact]
    public void A_minimal_document_is_a_web_client()
    {
        var result = Parse(Valid());

        Assert.True(result.IsSuccess);
        Assert.Equal("Example Assistant", result.Value.ClientName);
        Assert.Equal(["https://client.example.com/callback"], result.Value.RedirectUris);
        Assert.False(result.Value.IsNative);
        Assert.False(result.Value.RedirectsOnlyToLoopback);
    }

    [Fact]
    public void A_document_as_real_clients_publish_it_is_accepted()
    {
        var document = Valid();
        document["client_uri"] = "https://client.example.com";
        document["logo_uri"] = "https://client.example.com/logo.png";
        document["redirect_uris"] = new JsonArray("http://localhost/callback", "http://127.0.0.1/callback");
        document["grant_types"] = new JsonArray("authorization_code", "refresh_token", "urn:ietf:params:oauth:grant-type:jwt-bearer");
        document["response_types"] = new JsonArray("code");
        document["token_endpoint_auth_method"] = "none";
        document["application_type"] = "native";

        var result = Parse(document);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.IsNative);
        Assert.True(result.Value.RedirectsOnlyToLoopback);
    }

    [Theory]
    [InlineData("https://client.example.com/callback", "http://localhost/callback")]
    [InlineData("https://client.example.com/callback")]
    public void Any_remote_redirect_uri_means_not_loopback_only(params string[] redirectUris) =>
        Assert.False(Parse(With("redirect_uris", redirectUris)).Value.RedirectsOnlyToLoopback);

    [Theory]
    [InlineData("http://localhost:3118/callback")]
    [InlineData("http://127.0.0.1/callback")]
    [InlineData("http://[::1]/callback")]
    [InlineData("https://client.example.com/callback?tenant=1")]
    public void Https_and_loopback_http_redirect_uris_are_accepted(string redirectUri) =>
        Assert.True(Parse(With("redirect_uris", new[] { redirectUri })).IsSuccess);

    [Theory]
    [InlineData("http://client.example.com/callback")]
    [InlineData("http://localhost.example.com/callback")]
    [InlineData("https://client.example.com/callback#")]
    [InlineData("https://client.example.com/callback#part")]
    [InlineData("com.example.app:/callback")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/callback")]
    [InlineData("")]
    [InlineData("https://client.example.com/callback?iss=https://auth.example.com")]
    [InlineData("https://client.example.com/callback?a=1&%69ss=x")]
    [InlineData("https://client.example.com/callback?=")]
    public void Other_redirect_uris_are_refused(string redirectUri) =>
        AssertInvalid(With("redirect_uris", new[] { "https://client.example.com/callback", redirectUri }), "redirect_uris");

    [Fact]
    public void Redirect_uris_must_be_a_list_with_an_entry()
    {
        AssertInvalid(With("redirect_uris", null), "redirect_uris");
        AssertInvalid(With("redirect_uris", Array.Empty<string>()), "redirect_uris");
        AssertInvalid(With("redirect_uris", "https://client.example.com/callback"), "redirect_uris");
        AssertInvalid(With("redirect_uris", new[] { 1 }), "redirect_uris");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://client.example.com/oauth/other")]
    [InlineData("https://client.example.com/oauth/Client-Metadata")]
    [InlineData("https://client.example.com/oauth/client-metadata/")]
    public void The_client_id_must_be_the_url_of_the_document(string? clientId) =>
        AssertInvalid(With("client_id", clientId), "client_id");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Example\nAssistant")]
    [InlineData("Example\u0000")]
    [InlineData("Example\u2028Assistant")]
    [InlineData("Example \u202EtnatsissA")]
    [InlineData("\u2066Example\u2069")]
    [InlineData("Example\u200BAssistant")]
    [InlineData("\u200B")]
    [InlineData("\u3164")]
    [InlineData("\uFFA0")]
    [InlineData("\u2800")]
    [InlineData("\uFEFF")]
    [InlineData("\u00AD")]
    [InlineData("Example\U000E0041")]
    [InlineData("\U000E0041")]
    [InlineData("\u200D")]
    [InlineData("!?")]
    public void The_client_name_must_be_a_readable_line(string? name) => AssertInvalid(With("client_name", name), "client_name");

    [Theory]
    [InlineData("\u0646\u0645\u06CC\u200C\u062E\u0648\u0627\u0647\u0645")]
    [InlineData("\u0915\u094D\u200D\u0937")]
    [InlineData("\U00020000")]
    [InlineData("7")]
    [InlineData("Caf\u00E9 \U0001F600")]
    public void Names_in_any_script_are_accepted(string name) => Assert.Equal(name, Parse(With("client_name", name)).Value.ClientName);

    [Fact]
    public void The_client_name_is_limited_like_other_display_names()
    {
        Assert.True(Parse(With("client_name", new string('n', 200))).IsSuccess);
        AssertInvalid(With("client_name", new string('n', 201)), "client_name");
    }

    [Theory]
    [InlineData("client_secret_basic")]
    [InlineData("private_key_jwt")]
    [InlineData("")]
    public void Only_public_clients_are_accepted(string method) =>
        AssertInvalid(With("token_endpoint_auth_method", method), "token_endpoint_auth_method");

    [Fact]
    public void A_document_with_a_secret_is_refused()
    {
        AssertInvalid(With("client_secret", "hush"), "secret");
        AssertInvalid(With("client_secret_expires_at", 0), "secret");
    }

    [Fact]
    public void The_listed_grant_and_response_types_must_include_the_code_flow()
    {
        AssertInvalid(With("grant_types", new[] { "refresh_token" }), "grant_types");
        AssertInvalid(With("grant_types", "authorization_code"), "grant_types");
        AssertInvalid(With("response_types", new[] { "token" }), "response_types");
        AssertInvalid(With("response_types", Array.Empty<string>()), "response_types");
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html></html>")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    [InlineData("{\"client_id\":")]
    [InlineData("{\"client_id\":\"\\ud800\"}")]
    public void Anything_but_a_json_object_is_refused(string body) =>
        Assert.False(ClientMetadataParser.Parse(ClientId, Encoding.UTF8.GetBytes(body)).IsSuccess);

    private static JsonObject Valid() => new()
    {
        ["client_id"] = ClientId,
        ["client_name"] = "Example Assistant",
        ["redirect_uris"] = new JsonArray("https://client.example.com/callback"),
    };

    private static JsonObject With(string name, object? value)
    {
        var document = Valid();

        if (value is null)
        {
            document.Remove(name);
        }
        else
        {
            document[name] = JsonSerializer.SerializeToNode(value);
        }

        return document;
    }

    private static Common.Result<ClientMetadataDocument> Parse(JsonObject document) =>
        ClientMetadataParser.Parse(ClientId, Encoding.UTF8.GetBytes(document.ToJsonString()));

    private static void AssertInvalid(JsonObject document, string member)
    {
        var result = Parse(document);

        Assert.False(result.IsSuccess);
        Assert.Contains(member, result.Errors[0].Message, StringComparison.Ordinal);
    }
}
