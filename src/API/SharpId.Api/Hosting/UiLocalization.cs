using System.Globalization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using SharpId.Api.Localization;
using LocalizationOptions = SharpId.Application.Options.LocalizationOptions;

namespace SharpId.Api.Hosting;

/// <summary>Picks the login UI's culture from Accept-Language, while the Admin API runs in the default culture and stays English.</summary>
internal static class UiLocalization
{
    public static IServiceCollection AddUiLocalization(this IServiceCollection services)
    {
        services.AddLocalization();
        services.AddHttpContextAccessor();
        services.AddOptions<RequestLocalizationOptions>()
            .Configure<IOptions<LocalizationOptions>>((options, settings) =>
            {
                var cultures = LocalizationOptions.SupportedCultures.Select(CultureInfo.GetCultureInfo).ToList();
                options.DefaultRequestCulture = new RequestCulture(settings.Value.DefaultCulture);
                options.SupportedCultures = cultures;
                options.SupportedUICultures = cultures;
                options.RequestCultureProviders = [new AcceptLanguageHeaderRequestCultureProvider()];
            });
        services.AddOptions<MvcOptions>()
            .Configure<IStringLocalizerFactory, IHttpContextAccessor>((options, factory, accessor) =>
                LocalizeModelBinding(options.ModelBindingMessageProvider, factory.Create(typeof(UiText)), accessor));

        return services;
    }

    public static WebApplication UseUiLocalization(this WebApplication app)
    {
        app.UseWhen(context => !IsAdminApi(context), ui => ui.UseRequestLocalization());
        app.UseWhen(IsAdminApi, api => api.Use(async (context, next) =>
        {
            var culture = CultureInfo.GetCultureInfo(
                context.RequestServices.GetRequiredService<IOptions<LocalizationOptions>>().Value.DefaultCulture);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            await next(context);
        }));

        return app;
    }

    private static bool IsAdminApi(HttpContext context) => context.Request.Path.StartsWithSegments(AdminApiGate.ApiPath);

    // The provider is shared by every controller, so it tells the Admin API apart by the request and keeps the framework's English there.
    private static void LocalizeModelBinding(
        DefaultModelBindingMessageProvider provider, IStringLocalizer text, IHttpContextAccessor accessor)
    {
        var english = new DefaultModelBindingMessageProvider();

        bool Ui() => accessor.HttpContext is not { } context || !IsAdminApi(context);

        provider.SetMissingBindRequiredValueAccessor(name =>
            Ui() ? text["ModelBinding.MissingBindRequiredValue", name] : english.MissingBindRequiredValueAccessor(name));
        provider.SetMissingKeyOrValueAccessor(() =>
            Ui() ? text["ModelBinding.MissingKeyOrValue"] : english.MissingKeyOrValueAccessor());
        provider.SetMissingRequestBodyRequiredValueAccessor(() =>
            Ui() ? text["ModelBinding.MissingRequestBodyRequiredValue"] : english.MissingRequestBodyRequiredValueAccessor());
        provider.SetValueMustNotBeNullAccessor(value =>
            Ui() ? text["ModelBinding.ValueMustNotBeNull", value] : english.ValueMustNotBeNullAccessor(value));
        provider.SetAttemptedValueIsInvalidAccessor((value, name) =>
            Ui() ? text["ModelBinding.AttemptedValueIsInvalid", value, name] : english.AttemptedValueIsInvalidAccessor(value, name));
        provider.SetNonPropertyAttemptedValueIsInvalidAccessor(value =>
            Ui() ? text["ModelBinding.NonPropertyAttemptedValueIsInvalid", value] : english.NonPropertyAttemptedValueIsInvalidAccessor(value));
        provider.SetUnknownValueIsInvalidAccessor(name =>
            Ui() ? text["ModelBinding.UnknownValueIsInvalid", name] : english.UnknownValueIsInvalidAccessor(name));
        provider.SetNonPropertyUnknownValueIsInvalidAccessor(() =>
            Ui() ? text["ModelBinding.NonPropertyUnknownValueIsInvalid"] : english.NonPropertyUnknownValueIsInvalidAccessor());
        provider.SetValueIsInvalidAccessor(value =>
            Ui() ? text["ModelBinding.ValueIsInvalid", value] : english.ValueIsInvalidAccessor(value));
        provider.SetValueMustBeANumberAccessor(name =>
            Ui() ? text["ModelBinding.ValueMustBeANumber", name] : english.ValueMustBeANumberAccessor(name));
        provider.SetNonPropertyValueMustBeANumberAccessor(() =>
            Ui() ? text["ModelBinding.NonPropertyValueMustBeANumber"] : english.NonPropertyValueMustBeANumberAccessor());
    }
}
