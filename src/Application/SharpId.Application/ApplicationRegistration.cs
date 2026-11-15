using FluentValidation;
using Mapster;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SharpId.Application.Authorization;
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
        services.AddScoped<UserService>();
        services.AddScoped<AuthorizationService>();
        services.AddScoped<TokenService>();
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
