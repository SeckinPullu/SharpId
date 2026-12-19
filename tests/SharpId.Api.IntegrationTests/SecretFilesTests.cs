using Microsoft.AspNetCore.Builder;
using SharpId.Api.Hosting;

namespace SharpId.Api.IntegrationTests;

/// <summary>Builds the real host configuration, so the secret files sit among the sources the framework adds.</summary>
public sealed class SecretFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("sharpid-secret-files-").FullName;
    private readonly string _prefix = "SecretFilesTest" + Guid.NewGuid().ToString("N");

    [Fact]
    public void Files_override_json_settings_and_environment_variables_override_files()
    {
        var secrets = Directory.CreateDirectory(Path.Combine(_root, "secrets")).FullName;
        File.WriteAllText(Path.Combine(_root, "appsettings.json"), $$"""
            { "{{_prefix}}": { "FromJson": "json", "FromFile": "json", "FromEnvironment": "json" } }
            """);
        File.WriteAllText(Path.Combine(secrets, $"{_prefix}__FromFile"), "file\n");
        File.WriteAllText(Path.Combine(secrets, $"{_prefix}__FromEnvironment"), "file");
        File.WriteAllText(Path.Combine(secrets, $"{_prefix}__FromCommandLine"), "file");
        Environment.SetEnvironmentVariable($"{_prefix}__FromEnvironment", "environment");

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = _root,
            Args = [$"--{_prefix}:FromCommandLine=command-line"],
        });
        builder.Configuration.AddSecretFiles(secrets);
        var section = builder.Configuration.GetSection(_prefix);

        Assert.Equal("json", section["FromJson"]);
        Assert.Equal("file", section["FromFile"]);
        Assert.Equal("environment", section["FromEnvironment"]);
        Assert.Equal("command-line", section["FromCommandLine"]);
    }

    [Fact]
    public void A_missing_directory_adds_nothing_and_fails_nothing()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = _root });

        builder.Configuration.AddSecretFiles(Path.Combine(_root, "missing"));

        Assert.Null(builder.Configuration[$"{_prefix}:FromFile"]);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable($"{_prefix}__FromEnvironment", null);
        Directory.Delete(_root, recursive: true);
    }
}
