using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SharpId.Api.Controllers.Admin;

/// <summary>Logs every successful Admin API write with the calling client, the operation and the target's ID.</summary>
internal sealed class AdminWriteLog(ILogger<AdminWriteLog> logger) : IActionFilter
{
    private const string IdRouteValue = "id";

    public void OnActionExecuting(ActionExecutingContext context)
    {
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var method = context.HttpContext.Request.Method;
        var status = (context.Result as IStatusCodeActionResult)?.StatusCode ?? context.HttpContext.Response.StatusCode;

        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || context.Exception is not null || status is < 200 or >= 300)
        {
            return;
        }

        var target = context.Result is CreatedAtActionResult created
            ? created.RouteValues?[IdRouteValue]
            : context.RouteData.Values[IdRouteValue] is string id ? ClientIdRoute.Decode(context.HttpContext, id) : null;

        logger.LogInformation(
            "Admin client {CallerId} ran {Operation} on {TargetId}",
            context.HttpContext.User.GetClaim(Claims.ClientId) ?? context.HttpContext.User.GetClaim(Claims.Subject),
            $"{context.RouteData.Values["controller"]}.{context.RouteData.Values["action"]}",
            target);
    }
}
