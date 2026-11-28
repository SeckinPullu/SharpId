using System.Runtime.CompilerServices;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>Keeps in-memory hosts off inotify before the first one starts.</summary>
internal static class FileWatching
{
    // Parallel hosts each watch config files and wwwroot, which exhausts the inotify limit of CI runners (128).
    [ModuleInitializer]
    internal static void UsePolling()
    {
        Environment.SetEnvironmentVariable("DOTNET_USE_POLLING_FILE_WATCHER", "true");
        Environment.SetEnvironmentVariable("DOTNET_hostBuilder__reloadConfigOnChange", "false");
    }
}
