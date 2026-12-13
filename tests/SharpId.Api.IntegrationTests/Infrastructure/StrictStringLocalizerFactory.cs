using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>Fails a request that asks for a UI text no resource holds, instead of showing the key or the English fallback.</summary>
internal sealed class StrictStringLocalizerFactory(IStringLocalizerFactory inner) : IStringLocalizerFactory
{
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<ResourceManagerStringLocalizerFactory>();
        services.AddSingleton<IStringLocalizerFactory>(provider =>
            new StrictStringLocalizerFactory(provider.GetRequiredService<ResourceManagerStringLocalizerFactory>()));
    }

    public IStringLocalizer Create(Type resourceSource) => new StrictStringLocalizer(inner.Create(resourceSource));

    public IStringLocalizer Create(string baseName, string location) => new StrictStringLocalizer(inner.Create(baseName, location));

    private sealed class StrictStringLocalizer(IStringLocalizer inner) : IStringLocalizer
    {
        public LocalizedString this[string name] => Found(inner[name]);

        public LocalizedString this[string name, params object[] arguments] => Found(inner[name, arguments]);

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => inner.GetAllStrings(includeParentCultures);

        private static LocalizedString Found(LocalizedString text) =>
            text.ResourceNotFound ? throw new InvalidOperationException($"The UI text {text.Name} is missing.") : text;
    }
}
