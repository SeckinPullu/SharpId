using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ActionConstraints;

namespace SharpId.Api.Filters;

/// <summary>Selects an action only for a form post carrying the named field, such as the button that was pressed.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class FormValueRequiredAttribute(string name) : ActionMethodSelectorAttribute
{
    public override bool IsValidForRequest(RouteContext routeContext, ActionDescriptor action)
    {
        var request = routeContext.HttpContext.Request;

        return HttpMethods.IsPost(request.Method)
            && request.HasFormContentType
            && !string.IsNullOrEmpty(request.Form[name]);
    }
}
