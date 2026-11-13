using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>Makes every in-memory request arrive from one address, as if sent by a proxy there.</summary>
internal sealed class FixedRemoteAddress(IPAddress address) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            context.Connection.RemoteIpAddress = address;

            return nextMiddleware(context);
        });
        next(app);
    };
}
