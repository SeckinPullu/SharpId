using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using SharpId.Application.Abstractions.Authorization;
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

                // Implicit, hybrid and password flows stay off; refresh tokens and client credentials arrive in Slice 6.
                server.AllowAuthorizationCodeFlow().RequireProofKeyForCodeExchange();
                server.RegisterScopes([.. StandardScopes.All]);
                server.RegisterClaims(
                    Claims.Subject, Claims.Email, Claims.EmailVerified, Claims.GivenName, Claims.FamilyName,
                    Claims.Name, Claims.UpdatedAt, Claims.PhoneNumber, Claims.PhoneNumberVerified, Claims.AuthenticationTime);

                // Resource servers validate access tokens with JWKS alone.
                server.DisableAccessTokenEncryption();
                server.AddEventHandler(UseIssuerForDiscovery.Descriptor);
                server.AddEventHandler(SendEndSessionErrorsToLogin.Descriptor);

                server.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableUserInfoEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough();
            });

        services.AddSingleton(new SendEndSessionErrorsToLogin(loginPath));
        services.AddSingleton<ServerKeyRing>();
        services.AddHostedService<ServerKeyLoader>();
        services.AddSingleton<IConfigureOptions<OpenIddictServerOptions>, ServerOptionsSetup>();
        services.AddSingleton<IConfigureOptions<OpenIddictServerAspNetCoreOptions>, TransportSecuritySetup>();
        services.AddScoped<IClientDirectory, OpenIddictClientDirectory>();
        services.AddScoped<IConsentStore, OpenIddictConsentStore>();

        return services;
    }

    public static IHealthChecksBuilder AddServerKeysCheck(this IHealthChecksBuilder builder, params string[] tags) =>
        builder.AddCheck<ServerKeysHealthCheck>("server-keys", tags: tags);

    /// <summary>Applies SharpId's settings and keys; it first runs once the key ring is loaded.</summary>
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
            options.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain);
            options.ClientAuthenticationMethods.Remove(ClientAuthenticationMethods.PrivateKeyJwt);
            options.SigningCredentials.Add(ring.SigningCredentials);
            options.EncryptionCredentials.Add(ring.EncryptingCredentials);
        }
    }

    private sealed class TransportSecuritySetup(IOptions<ServerOptions> server) : IConfigureOptions<OpenIddictServerAspNetCoreOptions>
    {
        public void Configure(OpenIddictServerAspNetCoreOptions options) =>
            options.DisableTransportSecurityRequirement = !server.Value.RequireHttps;
    }
}
