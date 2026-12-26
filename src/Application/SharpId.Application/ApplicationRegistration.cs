using FluentValidation;
using Mapster;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SharpId.Application.Authorization;
using SharpId.Application.Bootstrap;
using SharpId.Application.ClientMetadata;
using SharpId.Application.Clients;
using SharpId.Application.Roles;
using SharpId.Application.Scopes;
using SharpId.Application.Users;

namespace SharpId.Application;

public static class ApplicationRegistration
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(CreateMappingConfig());
        services.AddSingleton<IValidator<EmailAvailabilityRequest>, EmailAvailabilityRequestValidator>();
        services.AddSingleton<IValidator<RegisterUserRequest>, RegisterUserRequestValidator>();
        services.AddSingleton<IValidator<SignInRequest>, SignInRequestValidator>();
        services.AddSingleton<IValidator<ClientRequest>, ClientRequestValidator>();
        services.AddSingleton<IValidator<ScopeRequest>, ScopeRequestValidator>();
        services.AddSingleton<IValidator<RoleRequest>, RoleRequestValidator>();
        services.AddSingleton<IValidator<CreateUserRequest>, CreateUserRequestValidator>();
        services.AddSingleton<IValidator<UpdateUserRequest>, UpdateUserRequestValidator>();
        services.AddSingleton<IValidator<SetPasswordRequest>, SetPasswordRequestValidator>();
        services.AddSingleton<IValidator<ForgotPasswordRequest>, ForgotPasswordRequestValidator>();
        services.AddSingleton<IValidator<ResetPasswordRequest>, ResetPasswordRequestValidator>();
        services.AddScoped<UserService>();
        services.AddScoped<AccountEmailService>();
        services.AddScoped<MfaService>();
        services.AddScoped<AuthorizationService>();
        services.AddScoped<TokenService>();
        services.AddScoped<ResourceService>();
        services.AddScoped<ClientService>();

        // One instance for the process, so simultaneous requests for a client share one fetch.
        services.AddSingleton<ClientMetadataService>();
        services.AddScoped<ScopeService>();
        services.AddScoped<BootstrapService>();
        services.AddScoped<RoleService>();
        services.AddScoped<UserManagementService>();
        services.TryAddSingleton(TimeProvider.System);

        return services;
    }

    /// <summary>Builds the entity to DTO mappings from every register in this assembly.</summary>
    public static TypeAdapterConfig CreateMappingConfig()
    {
        var config = new TypeAdapterConfig
        {
            RequireExplicitMapping = true,
            RequireDestinationMemberSource = true,
        };
        config.Scan(typeof(AssemblyMarker).Assembly);

        return config;
    }
}
