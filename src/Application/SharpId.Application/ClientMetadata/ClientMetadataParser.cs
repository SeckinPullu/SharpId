using System.Globalization;
using System.Text;
using System.Text.Json;
using SharpId.Application.Clients;
using SharpId.Application.Common;

namespace SharpId.Application.ClientMetadata;

/// <summary>Reads a client metadata document and names the first rule it breaks.</summary>
internal static class ClientMetadataParser
{
    public const string InvalidCode = "client_metadata.invalid";

    private const string NoAuthentication = "none";
    private const string CodeResponseType = "code";
    private const string NativeApplication = "native";
    private const string IssuerParameter = "iss";

    public static Result<ClientMetadataDocument> Parse(string clientId, ReadOnlyMemory<byte> body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);

            return json.RootElement.ValueKind == JsonValueKind.Object
                ? Read(clientId, json.RootElement)
                : Invalid("it is not a JSON object.");
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // Reading a string with an unpaired surrogate throws InvalidOperationException.
            return Invalid("it is not valid JSON.");
        }
    }

    private static Result<ClientMetadataDocument> Read(string clientId, JsonElement root)
    {
        if (Text(root, "client_id") != clientId)
        {
            return Invalid("client_id is not the URL of the document.");
        }

        if (Text(root, "client_name") is not { } name || string.IsNullOrWhiteSpace(name)
            || name.Length > ClientRequestValidator.MaxDisplayNameLength || !IsReadable(name))
        {
            return Invalid(
                $"client_name must be 1 to {ClientRequestValidator.MaxDisplayNameLength} characters with a letter or digit and without control or invisible characters.");
        }

        if (Texts(root, "redirect_uris") is not { Count: > 0 } redirectUris || !redirectUris.All(IsRedirectUri))
        {
            return Invalid("redirect_uris must list https URIs, or http ones on a loopback host, without a fragment.");
        }

        if (root.TryGetProperty("client_secret", out _) || root.TryGetProperty("client_secret_expires_at", out _))
        {
            return Invalid("it must not contain a client secret.");
        }

        if (Has(root, "token_endpoint_auth_method") && Text(root, "token_endpoint_auth_method") != NoAuthentication)
        {
            return Invalid("token_endpoint_auth_method must be none.");
        }

        // Other listed values are ignored, since the client only ever gets the code flow and refresh tokens.
        if (Has(root, "grant_types") && Texts(root, "grant_types")?.Contains(GrantTypes.AuthorizationCode) != true)
        {
            return Invalid("grant_types must include authorization_code.");
        }

        if (Has(root, "response_types") && Texts(root, "response_types")?.Contains(CodeResponseType) != true)
        {
            return Invalid("response_types must include code.");
        }

        return Result.Success(new ClientMetadataDocument(
            name.Trim(),
            [.. redirectUris.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            Text(root, "application_type") == NativeApplication));
    }

    private static bool IsRedirectUri(string value) =>
        UriRules.TryParse(value, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || UriRules.IsLoopbackHttp(uri))
        && HasUsableQuery(uri);

    // OpenIddict stores no redirect URI with an iss parameter, which could pose as the issuer, or with a nameless one.
    private static bool HasUsableQuery(Uri uri) =>
        uri.Query.TrimStart('?').Split(['&', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(parameter => Uri.UnescapeDataString(parameter.Split('=')[0]))
            .All(name => name.Length > 0 && !name.Equals(IssuerParameter, StringComparison.OrdinalIgnoreCase));

    private static bool IsReadable(string name) =>
        !name.EnumerateRunes().Any(IsHidden) && name.EnumerateRunes().Any(Rune.IsLetterOrDigit);

    // Such characters could make a name look empty, or read as something else, on the consent page.
    private static bool IsHidden(Rune rune) => rune.Value switch
    {
        // Scripts such as Persian and Hindi need the zero width joiners.
        0x200C or 0x200D => false,

        // The Hangul fillers count as letters and are blank.
        0x115F or 0x1160 or 0x3164 or 0xFFA0 => true,
        _ => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator,
    };

    private static bool Has(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static List<string>? Texts(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            && value.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String)
            ? [.. value.EnumerateArray().Select(item => item.GetString()!)]
            : null;

    private static Result<ClientMetadataDocument> Invalid(string problem) =>
        Result.Failure<ClientMetadataDocument>(new Error(InvalidCode, "The client metadata document is not valid: " + problem));
}
