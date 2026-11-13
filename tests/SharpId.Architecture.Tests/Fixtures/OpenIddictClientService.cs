using OpenIddict.Abstractions;

namespace SharpId.Application.Services;

internal sealed class OpenIddictClientService
{
    public object Create() => new FixtureApplicationManager();
}
