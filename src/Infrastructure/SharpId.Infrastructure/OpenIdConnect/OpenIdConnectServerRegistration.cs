using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Application.Authorization;
using SharpId.Application.Options;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SharpId.Infrastructure.OpenIdConnect;

public static class OpenIdConnectServerRegistration
{
    public const string AuthorizationPath = "connect/authorize";
    public const string TokenPath = "connect/token";
    public const string UserInfoPath = "connect/userinfo";
    public const string EndSessionPath = "connect/endsession";
    public const string JwksPath = ".well-known/jwks";

    /// <summary>Registers the OpenIddict server; <paramref name="useStores"/> plugs in the database stores.</summary>
    public static IServiceCollection AddOpenIdConnectServer(
        this IServiceCollection services, Action<OpenIddictCoreBuilder> useStores, PathString loginPath)
    {
        ArgumentNullException.ThrowIfNull(useStores);

        services.AddOpenIddict()
            .AddCore(useStores)
            .AddServer(server =>
            {
                server.SetAuthorizationEndpointUris(AuthorizationPath)
                    .SetTokenEndpointUris(TokenPath)
                    .SetUserInfoEndpointUris(UserInfoPath)
                    .SetEndSessionEndpointUris(EndSessionPath)
                    .SetJsonWebKeySetEndpointUris(JwksPath);

                // Implicit, hybrid and password flows stay off. Refresh tokens roll: every use returns a new one.
                server.AllowAuthorizationCodeFlow().RequireProofKeyForCodeExchange();
                server.AllowRefreshTokenFlow();
                server.AllowClientCredentialsFlow();
                server.RegisterScopes([.. StandardScopes.All, AdminApi.Scope]);
                server.RegisterClaims(
                    Claims.Subject, Claims.Email, Claims.EmailVerified, Claims.GivenName, Claims.FamilyName,
                    Claims.Name, Claims.UpdatedAt, Claims.PhoneNumber, Claims.PhoneNumberVerified, Claims.AuthenticationTime, Claims.Role);

                // Resource servers validate access tokens with JWKS alone.
                server.DisableAccessTokenEncryption();

                // Resources come from the stored scopes, so the handlers below decide instead of a static list and client permissions.
                server.DisableResourceValidation().IgnoreResourcePermissions();
                server.AddEventHandler(ValidateRequestedResource.AuthorizationDescriptor);
                server.AddEventHandler(ValidateRequestedResource.TokenDescriptor);
                server.AddEventHandler(UseIssuerForDiscovery.Descriptor);
                server.AddEventHandler(AdvertisePublicClients.Descriptor);

                // OpenIddict knows registered clients only, so these fetch, check and answer for metadata clients.
                server.AddEventHandler(ResolveMetadataClient.AuthorizationDescriptor);
                server.AddEventHandler(ResolveMetadataClient.TokenDescriptor);
                server.AddEventHandler(SetMetadataClientErrorStatus.AuthorizationDescriptor);
                server.AddEventHandler(SetMetadataClientErrorStatus.TokenDescriptor);
                server.RemoveEventHandler(OpenIddictServerHandlers.Authentication.ValidateScopePermissions.Descriptor);
                server.RemoveEventHandler(OpenIddictServerHandlers.Exchange.ValidateScopePermissions.Descriptor);
                server.AddEventHandler(ValidateClientScopes.AuthorizationDescriptor);
                server.AddEventHandler(ValidateClientScopes.TokenDescriptor);
                server.AddEventHandler(SendEndSessionErrorsToLogin.Descriptor);
                server.AddEventHandler(LogRefreshTokenReuse.Descriptor);
                server.AddEventHandler(RejectUserOnlyScopesForClientCredentials.Descriptor);
                server.AddEventHandler(RejectAdminScopeForUsers.Descriptor);
                server.AddEventHandler(AttachResources.Descriptor);

                server.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough()
                    .EnableUserInfoEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough();
            })
            // The Admin API validates access tokens with the server's own keys, so it accepts only tokens issued for it.
            .AddValidation(validation =>
            {
                validation.UseLocalServer();
                validation.AddAudiences(AdminApi.Resource);
                validation.UseAspNetCore();
            });

        services.AddSingleton(new SendEndSessionErrorsToLogin(loginPath));
        services.AddSingleton<ServerKeyRing>();
        services.AddSingleton<SigningCertificates>();
        services.AddSingleton<IValidateOptions<KeyOptions>, SigningCertificateValidator>();
        services.AddSingleton<ServerKeyRefresher>();
        services.AddHostedService<ServerKeyLoader>();
        services.AddSingleton<IConfigureOptions<OpenIddictServerOptions>, ServerOptionsSetup>();
        services.AddSingleton<IConfigureOptions<OpenIddictServerAspNetCoreOptions>, TransportSecuritySetup>();
        services.AddScoped<IClientDirectory, OpenIddictClientDirectory>();
        services.AddScoped<IConsentStore, OpenIddictConsentStore>();
        services.AddScoped<IUserGrantStore, OpenIddictUserGrantStore>();
        services.AddScoped<IClientRegistry, OpenIddictClientRegistry>();
        services.AddSingleton<IMetadataClientStore, OpenIddictMetadataClientStore>();
        services.AddScoped<IScopeRegistry, OpenIddictScopeRegistry>();
        services.AddScoped<IScopeDirectory, OpenIddictScopeDirectory>();

        return services;
    }

    /// <summary>The authentication scheme of bearer tokens for the Admin API.</summary>
    public static string ValidationScheme => OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;

    public static IHealthChecksBuilder AddServerKeysCheck(this IHealthChecksBuilder builder, params string[] tags) =>
        builder.AddCheck<ServerKeysHealthCheck>("server-keys", tags: tags);

    /// <summary>Applies SharpId's settings and keys; it runs once the key ring is loaded and again after every key change.</summary>
    private sealed class ServerOptionsSetup(
        IOptions<ServerOptions> server,
        IOptions<TokenOptions> tokens,
        ServerKeyRing ring) : IConfigureOptions<OpenIddictServerOptions>
    {
        public void Configure(OpenIddictServerOptions options)
        {
            options.Issuer = new Uri(server.Value.Issuer!, UriKind.Absolute);
            options.AuthorizationCodeLifetime = tokens.Value.AuthorizationCodeLifetime;
            options.AccessTokenLifetime = tokens.Value.AccessTokenLifetime;
            options.IdentityTokenLifetime = tokens.Value.AccessTokenLifetime;
            options.RefreshTokenLifetime = tokens.Value.RefreshTokenLifetime;

            // Null rejects every reuse; OpenIddict then revokes the tokens of the authorization.
            options.RefreshTokenReuseLeeway = null;
            options.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain);
            options.ClientAuthenticationMethods.Remove(ClientAuthenticationMethods.PrivateKeyJwt);
            // OpenIddict signs and encrypts with the first credential. Its sort ranks all RSA keys, and all AES keys, equal,
            // and an insertion sort over this handful of keys keeps the ring's order; the rotation tests check it.
            options.SigningCredentials.AddRange(ring.SigningCredentials);
            options.EncryptionCredentials.AddRange(ring.EncryptingCredentials);
        }
    }

    private sealed class TransportSecuritySetup(IOptions<ServerOptions> server) : IConfigureOptions<OpenIddictServerAspNetCoreOptions>
    {
        public void Configure(OpenIddictServerAspNetCoreOptions options) =>
            options.DisableTransportSecurityRequirement = !server.Value.RequireHttps;
    }
}
