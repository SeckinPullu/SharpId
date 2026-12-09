using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;
using SharpId.Api.Localization;
using SharpId.Application.Authorization;
using SharpId.Application.Common;
using SharpId.Application.Users;

namespace SharpId.Api.IntegrationTests;

/// <summary>Checks the UI texts themselves, so a page never falls back to English or to a key.</summary>
public sealed partial class UiTextResourceTests
{
    private static readonly ResourceManager Resources = new(typeof(UiText).FullName!, typeof(UiText).Assembly);
    private static readonly Dictionary<string, string> English = Texts(CultureInfo.InvariantCulture);
    private static readonly Dictionary<string, string> Turkish = Texts(CultureInfo.GetCultureInfo("tr"));

    [Fact]
    public void English_and_turkish_hold_the_same_keys()
    {
        Assert.NotEmpty(English);
        Assert.Equal(English.Keys.Order(StringComparer.Ordinal), Turkish.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void No_text_is_empty() =>
        Assert.All(English.Values.Concat(Turkish.Values), value => Assert.False(string.IsNullOrWhiteSpace(value)));

    [Fact]
    public void Both_languages_use_the_same_placeholders() =>
        Assert.All(English, entry => Assert.True(
            Placeholders(entry.Value).SequenceEqual(Placeholders(Turkish[entry.Key])),
            $"{entry.Key} has placeholders {string.Join(",", Placeholders(entry.Value))} in English and {string.Join(",", Placeholders(Turkish[entry.Key]))} in Turkish."));

    [Fact]
    public void Every_user_and_mfa_error_has_a_text() =>
        Assert.All(
            ErrorsOf(typeof(UserErrors)).Concat(ErrorsOf(typeof(MfaErrors))),
            error => Assert.True(English.ContainsKey("Error." + (error.Key ?? error.Code)), $"No text for {error.Code}."));

    [Fact]
    public void Every_validation_key_has_a_text()
    {
        var keys = typeof(UserErrors.Keys).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToList();

        Assert.NotEmpty(keys);
        Assert.All(keys, key => Assert.True(English.ContainsKey("Error." + key), $"No text for {key}."));
    }

    [Fact]
    public void Every_openid_connect_scope_has_a_text() =>
        Assert.All(StandardScopes.All, scope => Assert.True(English.ContainsKey("Scope." + scope), $"No text for {scope}."));

    [Fact]
    public void The_english_error_texts_match_the_messages_the_admin_api_keeps() =>
        Assert.All(
            ErrorsOf(typeof(UserErrors)).Concat(ErrorsOf(typeof(MfaErrors))),
            error => Assert.Equal(error.Message, English["Error." + error.Code]));

    [Fact]
    public void The_english_scope_texts_match_the_descriptions_the_admin_api_lists() =>
        Assert.All(StandardScopes.All, scope => Assert.Equal(StandardScopes.Describe(scope).Description, English["Scope." + scope]));

    [Fact]
    public void Every_key_the_views_and_the_api_code_name_has_a_text()
    {
        var groups = English.Keys.Select(key => key[..key.IndexOf('.', StringComparison.Ordinal)]).ToHashSet(StringComparer.Ordinal);
        var named = SourceFiles()
            .SelectMany(file => StringLiteral().Matches(File.ReadAllText(file)).Select(match => (File: file, Key: match.Groups[1].Value)))
            .Where(literal => groups.Contains(literal.Key[..literal.Key.IndexOf('.', StringComparison.Ordinal)]))
            .ToList();

        Assert.Contains(named, literal => literal.Key == "Login.Heading");
        Assert.Contains(named, literal => literal.Key == "TooManyAttempts.Text");
        Assert.All(named, literal => Assert.True(
            literal.Key.EndsWith('.')
                ? English.Keys.Any(key => key.StartsWith(literal.Key, StringComparison.Ordinal))
                : English.ContainsKey(literal.Key),
            $"{Path.GetFileName(literal.File)} names {literal.Key}, which UiText.resx does not hold."));
    }

    // The views and the code that renders pages outside MVC, read from the source tree next to the solution.
    private static IEnumerable<string> SourceFiles()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SharpId.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var api = Path.Combine(directory.FullName, "src", "API", "SharpId.Api");

        return
        [
            .. Directory.EnumerateFiles(Path.Combine(api, "Views"), "*.cshtml", SearchOption.AllDirectories),
            .. new[] { "Controllers", "Hosting", "Localization", "Filters" }
                .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(api, folder), "*.cs", SearchOption.AllDirectories)),
        ];
    }

    private static IEnumerable<Error> ErrorsOf(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(property => property.PropertyType == typeof(Error))
            .Select(property => (Error)property.GetValue(null)!);

    private static Dictionary<string, string> Texts(CultureInfo culture) =>
        Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!);

    private static string[] Placeholders(string text) =>
        [.. Placeholder().Matches(text).Select(match => match.Value).Distinct().Order(StringComparer.Ordinal)];

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"""([A-Z][A-Za-z]*\.(?:[A-Za-z0-9_]+\.)*[A-Za-z0-9_]*)""")]
    private static partial Regex StringLiteral();
}
