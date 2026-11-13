using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SharpId.Application.Options;

namespace SharpId.Api.Filters;

/// <summary>Hides an action with 404 while registration is off, before antiforgery runs.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class RequireRegistrationAttribute : Attribute, IAuthorizationFilter, IOrderedFilter
{
    public int Order => int.MinValue;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (!context.HttpContext.RequestServices.GetRequiredService<RegistrationOptions>().Enabled)
        {
            context.Result = new NotFoundResult();
        }
    }
}
