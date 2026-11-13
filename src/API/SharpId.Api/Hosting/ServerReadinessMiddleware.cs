using SharpId.Infrastructure.OpenIdConnect;

namespace SharpId.Api.Hosting;

/// <summary>Answers 503 until the server keys are loaded, since OpenIddict cannot handle any request without them.</summary>
internal sealed class ServerReadinessMiddleware(RequestDelegate next, ServerKeyRing ring)
{
    private const string RetryAfterSeconds = "5";

    public Task InvokeAsync(HttpContext context)
    {
        if (ring.IsLoaded)
        {
            return next(context);
        }

        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.RetryAfter = RetryAfterSeconds;

        return Task.CompletedTask;
    }
}
