using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SharpId.Application;
using SharpId.Application.Options;
using SharpId.Infrastructure.Logging;
using SharpId.Infrastructure.Security;
using SharpId.Persistence.Context;

namespace SharpId.Api;

internal static class HostingExtensions
{
    private const string ReadyTag = "ready";
    private const string SessionCookie = "sharpid";
    private const string AntiforgeryCookie = "sharpid-antiforgery";
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);

    public static WebApplicationBuilder AddSharpIdServices(this WebApplicationBuilder builder)
    {
        builder.Services
            .AddValidatedOptions<DatabaseOptions>(builder.Configuration, DatabaseOptions.SectionName)
            .AddValidatedOptions<ServerOptions>(builder.Configuration, ServerOptions.SectionName)
            .AddValidatedOptions<LoggingOptions>(builder.Configuration, LoggingOptions.SectionName)
            .AddValidatedOptions<EncryptionOptions>(builder.Configuration, EncryptionOptions.SectionName)
            .AddValidatedOptions<RegistrationOptions>(builder.Configuration, RegistrationOptions.SectionName)
            .AddValidatedOptions<PasswordHashingOptions>(builder.Configuration, PasswordHashingOptions.SectionName);

        // Application services take plain options, since Application stays free of Microsoft.Extensions.Options.
        builder.Services.AddSingleton(provider => provider.GetRequiredService<IOptions<RegistrationOptions>>().Value);

        builder.Services.AddSharpIdLogging(builder.Configuration);
        builder.Services.AddFieldEncryption();
        builder.Services.AddPasswordHashing();
        builder.Services.AddPersistence();
        builder.Services.AddApplication();
        builder.Services.AddHealthChecks().AddDatabaseCheck(ReadyTag);
        builder.Services.AddSessionCookie();
        builder.Services.AddAntiforgery();
        builder.Services.AddOptions<AntiforgeryOptions>()
            .Configure<IOptions<ServerOptions>>((options, server) => ApplyCookiePolicy(options.Cookie, AntiforgeryCookie, server.Value));
        builder.Services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

        return builder;
    }

    public static WebApplication UseSharpIdPipeline(this WebApplication app)
    {
        app.UseHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.UseHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadyTag) });
        app.UseStaticFiles();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.Lifetime.ApplicationStarted.Register(() => WarnAboutInsecureSettings(app));

        return app;
    }

    private static void WarnAboutInsecureSettings(WebApplication app)
    {
        if (!app.Services.GetRequiredService<IOptions<ServerOptions>>().Value.RequireHttps)
        {
            app.Logger.LogWarning("Server:RequireHttps is off, which is safe for local development only");
        }
    }

    private static void AddSessionCookie(this IServiceCollection services)
    {
        services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.HttpOnly = true;

                // Lax keeps the cookie on the top-level redirect a client sends to the authorize endpoint.
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.ExpireTimeSpan = SessionLifetime;
                options.SlidingExpiration = true;
                options.LoginPath = "/account/login";
                options.LogoutPath = "/account/logout";
            });

        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<IOptions<ServerOptions>>((options, server) => ApplyCookiePolicy(options.Cookie, SessionCookie, server.Value));
    }

    // The __Host- prefix needs the Secure flag, so plain HTTP local development drops both.
    private static void ApplyCookiePolicy(CookieBuilder cookie, string name, ServerOptions server)
    {
        cookie.Name = server.RequireHttps ? "__Host-" + name : name;
        cookie.Path = "/";
        cookie.SecurePolicy = server.RequireHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    }

    private static IServiceCollection AddValidatedOptions<TOptions>(
        this IServiceCollection services, IConfiguration configuration, string sectionName)
        where TOptions : class
    {
        services.AddOptions<TOptions>()
            .Bind(configuration.GetSection(sectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        return services;
    }
}
