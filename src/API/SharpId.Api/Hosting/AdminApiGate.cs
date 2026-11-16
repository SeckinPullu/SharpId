using Microsoft.AspNetCore.Mvc.Controllers;
using SharpId.Api.Controllers.Admin;
using SharpId.Application.Options;

namespace SharpId.Api.Hosting;

/// <summary>Answers 404 for every Admin API endpoint while no admin client secret is configured.</summary>
internal sealed class AdminApiGate(RequestDelegate next, BootstrapOptions bootstrap)
{
    /// <summary>Where the JSON APIs live, whose failures are written as problem details.</summary>
    public static readonly PathString ApiPath = "/api";

    public Task InvokeAsync(HttpContext context)
    {
        if (!bootstrap.AdminApiEnabled && IsAdminEndpoint(context.GetEndpoint()))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;

            return Task.CompletedTask;
        }

        return next(context);
    }

    // Decided by the controller rather than the path, so no admin route can slip past the gate.
    private static bool IsAdminEndpoint(Endpoint? endpoint) =>
        endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action
        && AdminRoutePrefixConvention.IsAdminController(action.ControllerTypeInfo);
}
