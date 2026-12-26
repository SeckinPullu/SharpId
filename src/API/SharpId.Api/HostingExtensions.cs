using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SharpId.Api.Authentication;
using SharpId.Api.Controllers.Admin;
using SharpId.Api.Filters;
using SharpId.Api.Hosting;
using SharpId.Application;
using SharpId.Application.Options;
using SharpId.Infrastructure.BackgroundJobs;
using SharpId.Infrastructure.Bootstrap;
using SharpId.Infrastructure.Caching;
using SharpId.Infrastructure.ClientMetadata;
using SharpId.Infrastructure.Email;
using SharpId.Infrastructure.Logging;
using SharpId.Infrastructure.OpenIdConnect;
using SharpId.Infrastructure.Security;
using SharpId.Persistence.Context;

namespace SharpId.Api;

internal static class HostingExtensions
{
    private const string ReadyTag = "ready";
    private const string SessionCookie = "sharpid";
    private const string AntiforgeryCookie = "sharpid-antiforgery";
    private const string DataProtectionApplicationName = "SharpId";
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);

    public static WebApplicationBuilder AddSharpIdServices(this WebApplicationBuilder builder)
    {
        builder.Configuration.AddSecretFiles(SecretFiles.DefaultDirectory);

        builder.Services
            .AddValidatedOptions<DatabaseOptions>(builder.Configuration, DatabaseOptions.SectionName)
            .AddValidatedOptions<CacheOptions>(builder.Configuration, CacheOptions.SectionName)
            .AddValidatedOptions<ServerOptions>(builder.Configuration, ServerOptions.SectionName)
            .AddValidatedOptions<LoggingOptions>(builder.Configuration, LoggingOptions.SectionName)
            .AddValidatedOptions<EncryptionOptions>(builder.Configuration, EncryptionOptions.SectionName)
            .AddValidatedOptions<RegistrationOptions>(builder.Configuration, RegistrationOptions.SectionName)
            .AddValidatedOptions<PasswordHashingOptions>(builder.Configuration, PasswordHashingOptions.SectionName)
            .AddValidatedOptions<TokenOptions>(builder.Configuration, TokenOptions.SectionName)
            .AddValidatedOptions<KeyOptions>(builder.Configuration, KeyOptions.SectionName)
            .AddValidatedOptions<BrandingOptions>(builder.Configuration, BrandingOptions.SectionName)
            .AddValidatedOptions<LocalizationOptions>(builder.Configuration, LocalizationOptions.SectionName)
            .AddValidatedOptions<ProxyOptions>(builder.Configuration, ProxyOptions.SectionName)
            .AddValidatedOptions<BootstrapOptions>(builder.Configuration, BootstrapOptions.SectionName)
            .AddValidatedOptions<ApiDocsOptions>(builder.Configuration, ApiDocsOptions.SectionName)
            .AddValidatedOptions<EmailOptions>(builder.Configuration, EmailOptions.SectionName)
            .AddValidatedOptions<LockoutOptions>(builder.Configuration, LockoutOptions.SectionName)
            .AddValidatedOptions<RateLimitingOptions>(builder.Configuration, RateLimitingOptions.SectionName)
            .AddValidatedOptions<ClientMetadataOptions>(builder.Configuration, ClientMetadataOptions.SectionName);

        // Application services and views take plain options, since Application stays free of Microsoft.Extensions.Options.
        builder.Services.AddSingleton(provider => provider.GetRequiredService<IOptions<RegistrationOptions>>().Value);
        builder.Services.AddSingleton(provider => provider.GetRequiredService<IOptions<BrandingOptions>>().Value);
        builder.Services.AddSingleton(provider => provider.GetRequiredService<IOptions<ServerOptions>>().Value);
        builder.Services.AddSingleton(provider => provider.GetRequiredService<IOptions<BootstrapOptions>>().Value);
        builder.Services.AddSingleton(provider => provider.GetRequiredService<IOptions<EmailOptions>>().Value);
        builder.Services.AddSingleton(provider => provider.GetRequiredService<IOptions<LockoutOptions>>().Value);
        builder.Services.AddSingleton(provider => provider.GetRequiredService<IOptions<ClientMetadataOptions>>().Value);

        // Its constructor reads the files, so a bad file stops startup before any hosted service starts.
        builder.Services.AddSingleton<BrandingAssets>();
        builder.Services.AddHostedService(provider => provider.GetRequiredService<BrandingAssets>());

        builder.Services.AddSharpIdLogging(builder.Configuration);
        builder.Services.AddFieldEncryption();
        builder.Services.AddPasswordHashing();
        builder.Services.AddUserTokens();
        builder.Services.AddMfa();
        builder.Services.AddEmail();
        builder.Services.AddPersistence();
        builder.Services.AddCache();
        builder.Services.AddApplication();

        // After the migrations and before the server keys load, which hosted services follow in registration order.
        builder.Services.AddBootstrap();
        builder.Services.AddOpenIdConnectServer(core => core.UseSharpIdStores(), Authentication.SessionCookie.LoginPath);
        builder.Services.AddAuthorizationErrorPage();
        builder.Services.AddClientMetadataFetching();
        builder.Services.AddClientCaching();
        builder.Services.AddScopeCaching();
        builder.Services.AddBackgroundJobs();
        builder.Services.AddDataProtection().SetApplicationName(DataProtectionApplicationName).PersistKeysToSharpIdDatabase();
        builder.Services.AddHealthChecks().AddDatabaseCheck(ReadyTag).AddServerKeysCheck(ReadyTag);
        builder.Services.AddForwardedHeaders();
        builder.Services.AddSharpIdRateLimiting();
        builder.Services.AddSessionCookie();
        builder.Services.AddSingleton<ConfirmationTickets>();
        builder.Services.AddSingleton<MfaEnrollmentTickets>();
        builder.Services.AddSingleton<MfaChallengeCookie>();
        builder.Services.AddUiLocalization();
        builder.Services.AddAntiforgery();
        builder.Services.AddOptions<AntiforgeryOptions>()
            .Configure<IOptions<ServerOptions>>((options, server) => ApplyCookiePolicy(options.Cookie, AntiforgeryCookie, server.Value));
        builder.Services.AddControllersWithViews(options =>
            {
                options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
                options.Filters.Add(new UiLanguageHeadersFilter());
                options.Conventions.Add(new AdminRoutePrefixConvention());
            })
            .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = ApiProblems.FromModelState);
        builder.Services.AddAuthorizationBuilder().AddPolicy(AdminPolicy.Name, AdminPolicy.Configure);
        builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = ApiProblems.AddDefaultErrors);
        builder.Services.AddExceptionHandler<ConflictExceptionHandler>();
        builder.Services.AddApiDocs();

        return builder;
    }

    public static WebApplication UseSharpIdPipeline(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.UseHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadyTag) });
        app.UseMiddleware<ServerReadinessMiddleware>();

        // JSON API failures, including the empty ones authentication writes, become problem details.
        app.UseWhen(
            context => context.Request.Path.StartsWithSegments(AdminApiGate.ApiPath),
            api => api.UseExceptionHandler().UseStatusCodePages());

        // Before the rate limiter, whose page for rejected forms is localized too.
        app.UseUiLocalization();
        app.UseMiddleware<AdminApiGate>();
        app.UseStaticFiles();

        // Before authentication, where OpenIddict answers token requests it rejects, so those count too.
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapBranding();
        app.MapApiDocs();
        app.Lifetime.ApplicationStarted.Register(() => WarnAboutLimitedSettings(app));

        return app;
    }

    private static void WarnAboutLimitedSettings(WebApplication app)
    {
        if (!app.Services.GetRequiredService<IOptions<ServerOptions>>().Value.RequireHttps)
        {
            app.Logger.LogWarning("Server:RequireHttps is off, which is safe for local development only");
        }

        if (!app.Services.GetRequiredService<IOptions<EmailOptions>>().Value.Enabled)
        {
            app.Logger.LogWarning("Email:Provider is None, so no email is sent: confirmation is optional and password reset is off");
        }
    }

    // The issuer fixes the host, so only the client address and the scheme come from trusted proxies.
    private static void AddForwardedHeaders(this IServiceCollection services) =>
        services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IOptions<ProxyOptions>>((options, proxy) =>
            {
                // ASP.NET Core trusts loopback by default and every proxy once both lists are empty,
                // so without configured networks no forwarded header is read at all.
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();

                foreach (var network in proxy.Value.ParsedKnownNetworks)
                {
                    options.KnownIPNetworks.Add(network);
                }

                options.ForwardedHeaders = options.KnownIPNetworks.Count > 0
                    ? ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
                    : ForwardedHeaders.None;
            });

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
                options.LoginPath = Authentication.SessionCookie.LoginPath;
                options.LogoutPath = "/account/logout";
                options.Events.OnValidatePrincipal = Authentication.SessionCookie.RejectWithoutStampAsync;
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
