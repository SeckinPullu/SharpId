using System.Collections;
using System.Reflection;

namespace SharpId.Architecture.Tests;

/// <summary>Keeps the configuration reference in step with the options classes the server binds.</summary>
public sealed class ConfigurationReferenceTests
{
    private const string SectionNameField = "SectionName";
    private const string CollectionIndex = "N";
    private const string Delimiter = "__";

    private static readonly Assembly ApplicationAssembly = typeof(Application.AssemblyMarker).Assembly;

    [Fact]
    public void Every_bound_setting_is_documented()
    {
        var reference = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "configuration.md"));

        var missing = SettingKeys().Where(key => !reference.Contains($"`{key}`", StringComparison.Ordinal)).ToList();

        Assert.True(missing.Count == 0, "docs/configuration.md does not document " + string.Join(", ", missing));
    }

    // Guards the reflection above: a broken walk would find nothing and pass for any document.
    [Theory]
    [InlineData("Server__Issuer")]
    [InlineData("Email__Smtp__Password")]
    [InlineData("Proxy__KnownNetworks__N")]
    [InlineData("Bootstrap__Clients__N__ClientSecret")]
    [InlineData("Bootstrap__Clients__N__GrantTypes__N")]
    [InlineData("Keys__SigningCertificates__N__PfxPath")]
    [InlineData("RateLimiting__Token__Window")]
    public void Setting_keys_include_nested_and_collection_settings(string key) =>
        Assert.Contains(key, SettingKeys());

    [Theory]
    [InlineData("Bootstrap__AdminApiEnabled")]
    [InlineData("Proxy__ParsedKnownNetworks__N")]
    [InlineData("Email__Smtp__ResolvedSecurity")]
    public void Setting_keys_leave_out_computed_properties(string key) =>
        Assert.DoesNotContain(key, SettingKeys());

    [Fact]
    public void Setting_keys_include_settings_of_get_only_nested_objects() =>
        Assert.Equal(["Sample__Nested__Value", "Sample__Settable"], KeysOf(typeof(GetOnlyNestedSample), "Sample").Order());

    private static List<string> SettingKeys() =>
        ApplicationAssembly.GetTypes()
            .Select(type => (Type: type, Field: type.GetField(SectionNameField, BindingFlags.Public | BindingFlags.Static)))
            .Where(entry => entry.Field is { IsLiteral: true } && entry.Field.FieldType == typeof(string))
            .SelectMany(entry => KeysOf(entry.Type, (string)entry.Field!.GetRawConstantValue()!))
            .ToList();

    private static IEnumerable<string> KeysOf(Type type, string prefix)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(IsBound))
        {
            var key = prefix + Delimiter + property.Name;

            foreach (var nested in KeysOfValue(property.PropertyType, key))
            {
                yield return nested;
            }
        }
    }

    private static IEnumerable<string> KeysOfValue(Type type, string key)
    {
        if (IsScalar(type))
        {
            return [key];
        }

        if (ElementType(type) is { } element)
        {
            return KeysOfValue(element, key + Delimiter + CollectionIndex);
        }

        return KeysOf(type, key);
    }

    // The binder sets public setters, fills collections it can add to and binds into objects behind a getter;
    // a get-only scalar or read-only sequence is computed.
    private static bool IsBound(PropertyInfo property) =>
        property.GetIndexParameters().Length == 0
        && (property.SetMethod?.IsPublic == true
            || (property.GetMethod?.IsPublic == true
                && (IsMutableCollection(property.PropertyType) || IsNestedObject(property.PropertyType))));

    private static bool IsNestedObject(Type type) => type.IsClass && !IsScalar(type) && ElementType(type) is null;

    private static bool IsScalar(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;

        return underlying.IsPrimitive
            || underlying.IsEnum
            || underlying == typeof(string)
            || underlying == typeof(decimal)
            || underlying == typeof(TimeSpan)
            || underlying == typeof(Uri);
    }

    private static Type? ElementType(Type type) =>
        type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type)
            ? type.GetInterfaces().Append(type)
                .FirstOrDefault(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                ?.GetGenericArguments()[0]
            : null;

    private static bool IsMutableCollection(Type type) =>
        type.IsGenericType
        && (type.GetGenericTypeDefinition() == typeof(IList<>)
            || type.GetGenericTypeDefinition() == typeof(ICollection<>)
            || type.GetGenericTypeDefinition() == typeof(List<>));

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "SharpId.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("SharpId.slnx was not found above the test output directory.");
    }

    private sealed class GetOnlyNestedSample
    {
        public NestedSample Nested { get; } = new();

        public string? Settable { get; set; }

        public string Computed => Settable ?? string.Empty;
    }

    private sealed class NestedSample
    {
        public string? Value { get; set; }
    }
}
