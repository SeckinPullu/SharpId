using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using SharpId.Api.Controllers.Admin;
using SharpId.Application.Options;

namespace SharpId.Api.Hosting;

/// <summary>The OpenAPI document and Scalar, listing the JSON APIs only.</summary>
internal static class ApiDocs
{
    private const string BearerScheme = "Bearer";

    public static IServiceCollection AddApiDocs(this IServiceCollection services)
    {
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddOpenApi(options =>
        {
            // The login UI and the OpenID Connect endpoints are not JSON APIs.
            options.ShouldInclude = description =>
                description.ActionDescriptor is ControllerActionDescriptor action
                && AdminRoutePrefixConvention.IsAdminController(action.ControllerTypeInfo);
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "SharpId Admin API";
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes[BearerScheme] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    Description = "An access token of the sharpid-admin client with the sharpid.admin scope.",
                };
                document.Security ??= [];
                document.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(BearerScheme, document)] = [] });

                return Task.CompletedTask;
            });
        });

        return services;
    }

    /// <summary>Maps /openapi/v1.json and /scalar when ApiDocs:Enabled is on, or left out in Development.</summary>
    public static WebApplication MapApiDocs(this WebApplication app)
    {
        var enabled = app.Services.GetRequiredService<IOptions<ApiDocsOptions>>().Value.Enabled ?? app.Environment.IsDevelopment();

        if (enabled)
        {
            app.MapOpenApi();
            app.MapScalarApiReference();
        }

        return app;
    }
}
