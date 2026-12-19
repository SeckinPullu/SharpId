using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.KeyPerFile;
using Microsoft.Extensions.FileProviders;

namespace SharpId.Api.Hosting;

/// <summary>Reads settings from files named after their keys, as Docker and Kubernetes mount secrets.</summary>
internal static class SecretFiles
{
    public const string DefaultDirectory = "/run/secrets";

    /// <summary>Adds the files above the JSON settings and below environment variables and the command line.</summary>
    public static IConfigurationBuilder AddSecretFiles(this IConfigurationBuilder configuration, string directory)
    {
        var source = new KeyPerFileConfigurationSource
        {
            FileProvider = Directory.Exists(directory) ? new PhysicalFileProvider(directory) : null,
            Optional = true,
        };

        var environment = configuration.Sources
            .Select((candidate, index) => (candidate, index))
            .LastOrDefault(entry => entry.candidate is EnvironmentVariablesConfigurationSource { Prefix: null or "" });

        configuration.Sources.Insert(environment.candidate is null ? configuration.Sources.Count : environment.index, source);

        return configuration;
    }
}
