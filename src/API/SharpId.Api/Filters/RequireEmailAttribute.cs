using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SharpId.Application.Options;

namespace SharpId.Api.Filters;

/// <summary>Hides an action with 404 while no email provider is configured, before antiforgery runs.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class RequireEmailAttribute : Attribute, IAuthorizationFilter, IOrderedFilter
{
    public int Order => int.MinValue;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (!context.HttpContext.RequestServices.GetRequiredService<EmailOptions>().Enabled)
        {
            context.Result = new NotFoundResult();
        }
    }
}
