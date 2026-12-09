using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Net.Http.Headers;

namespace SharpId.Api.Filters;

/// <summary>Marks UI pages with their language, and caches that they differ by Accept-Language.</summary>
internal sealed class UiLanguageHeadersFilter : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ViewResult or PartialViewResult)
        {
            context.HttpContext.Response.Headers.Append(HeaderNames.Vary, HeaderNames.AcceptLanguage);
            context.HttpContext.Response.Headers.ContentLanguage = CultureInfo.CurrentUICulture.Name;
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}
